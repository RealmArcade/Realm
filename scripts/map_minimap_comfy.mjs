#!/usr/bin/env node
// Generates a top-down RTS minimap concept image with the local ComfyUI instance
// (Flux3_Text_To_Image workflow from D:\git\Realm\AssetGeneration\Generation\ComfyUI\Workflows).
//
// Usage:
//   node map_minimap_comfy.mjs --prompt "<style prompt>" --output "<file.png>" [--seed <n>] [--size 1024]
// Options:
//   --assetgen <dir>   AssetGeneration Generation folder (default D:\git\Realm\AssetGeneration\Generation)
//   --timeout <min>    Minutes to wait for the image (default 10)
//   --no-start         Do not start ComfyUI if it is not running

import { spawn } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';

function parseArgs(argv) {
  const args = { size: 1024, timeout: 10, seed: Math.floor(Math.random() * 1e15), start: true };
  for (let i = 2; i < argv.length; i++) {
    const key = argv[i];
    const value = argv[i + 1];
    if (key === '--prompt') { args.prompt = value; i++; }
    else if (key === '--output') { args.output = value; i++; }
    else if (key === '--seed') { args.seed = Number(value); i++; }
    else if (key === '--size') { args.size = Number(value); i++; }
    else if (key === '--assetgen') { args.assetgen = value; i++; }
    else if (key === '--timeout') { args.timeout = Number(value); i++; }
    else if (key === '--no-start') { args.start = false; }
  }
  return args;
}

function stripJsonComments(text) {
  return text
    .replace(/^\s*\/\/.*$/gm, '')
    .replace(/\/\*[\s\S]*?\*\//g, '');
}

function findConfig(assetgenDir) {
  const candidates = [
    path.join(assetgenDir, 'appsettings.json'),
    path.join(assetgenDir, 'bin', 'Debug', 'net10.0', 'appsettings.json'),
    path.join(assetgenDir, 'bin', 'Release', 'net10.0', 'appsettings.json'),
  ];
  for (const candidate of candidates) {
    if (fs.existsSync(candidate)) return candidate;
  }
  return null;
}

async function isComfyRunning(baseUrl) {
  try {
    const response = await fetch(`${baseUrl}/system_stats`, { signal: AbortSignal.timeout(2500) });
    return response.ok;
  } catch {
    return false;
  }
}

async function waitForServer(baseUrl, seconds) {
  const deadline = Date.now() + seconds * 1000;
  while (Date.now() < deadline) {
    if (await isComfyRunning(baseUrl)) return true;
    await new Promise(resolve => setTimeout(resolve, 1000));
  }
  return false;
}

function startComfy(config) {
  const comfy = config.ComfyUI;
  const installDir = comfy.InstallDir;
  const workspace = comfy.WorkspacePath || path.join(installDir, 'ComfyUI');
  let python = path.join(workspace, '.venv', 'Scripts', 'python.exe');
  if (!fs.existsSync(python)) python = path.join(installDir, 'python_embeded', 'python.exe');
  if (!fs.existsSync(python)) python = 'python';
  const mainPy = path.join(workspace, 'main.py');
  if (!fs.existsSync(mainPy)) {
    throw new Error(`ComfyUI main.py not found at ${mainPy}. Check ComfyUI.InstallDir in appsettings.json.`);
  }
  const args = [mainPy, '--feature-flag', 'show_signin_button=true', '--enable-manager'];
  if (comfy.SharedModelPathsConfig && fs.existsSync(comfy.SharedModelPathsConfig)) {
    args.push('--extra-model-paths-config', comfy.SharedModelPathsConfig);
  }
  const child = spawn(python, args, { detached: true, stdio: 'ignore', cwd: workspace });
  child.unref();
}

function outputDirectories(comfy) {
  const dirs = Array.isArray(comfy.OutputDirectory) ? comfy.OutputDirectory : [comfy.OutputDirectory];
  return dirs.filter(Boolean);
}

function buildPrompt(workflow, args) {
  const prompt = JSON.parse(JSON.stringify(workflow));
  if (prompt['135'] && prompt['135'].inputs) prompt['135'].inputs.value = args.prompt;
  if (prompt['133:107'] && prompt['133:107'].inputs) prompt['133:107'].inputs.seed = args.seed;
  if (prompt['133:106'] && prompt['133:106'].inputs) {
    prompt['133:106'].inputs.width = args.size;
    prompt['133:106'].inputs.height = args.size;
  }
  if (prompt['133:132'] && prompt['133:132'].inputs) {
    prompt['133:132'].inputs.width = args.size;
    prompt['133:132'].inputs.height = args.size;
  }
  if (prompt['54'] && prompt['54'].inputs) prompt['54'].inputs.value = false;
  const token = `mapgen_${Date.now()}`;
  if (prompt['10'] && prompt['10'].inputs) prompt['10'].inputs.filename_prefix = token;
  return { prompt, token };
}

async function main() {
  const args = parseArgs(process.argv);
  if (!args.prompt || !args.output) {
    console.error('Usage: node map_minimap_comfy.mjs --prompt "<prompt>" --output "<file.png>" [--seed <n>] [--size 1024]');
    process.exit(1);
  }

  const assetgenDir = args.assetgen || 'D:\\git\\Realm\\AssetGeneration\\Generation';
  const configPath = findConfig(assetgenDir);
  if (!configPath) throw new Error(`appsettings.json not found under ${assetgenDir}`);
  const config = JSON.parse(stripJsonComments(fs.readFileSync(configPath, 'utf8')));
  const baseUrl = (config.ComfyUIUrl || 'http://127.0.0.1:8188').replace(/\/$/, '');

  if (!(await isComfyRunning(baseUrl))) {
    if (!args.start) throw new Error(`ComfyUI is not running at ${baseUrl}.`);
    console.log(`ComfyUI not running. Starting it from ${config.ComfyUI.InstallDir}...`);
    startComfy(config);
    if (!(await waitForServer(baseUrl, 180))) {
      throw new Error(`ComfyUI did not become ready at ${baseUrl} within 180 seconds.`);
    }
  }

  const workflowPath = path.join(assetgenDir, 'ComfyUI', 'Workflows', 'Flux3_Text_To_Image.json');
  if (!fs.existsSync(workflowPath)) throw new Error(`Workflow not found: ${workflowPath}`);
  const workflow = JSON.parse(fs.readFileSync(workflowPath, 'utf8'));
  const { prompt, token } = buildPrompt(workflow, args);

  const submit = await fetch(`${baseUrl}/prompt`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ client_id: `mapgen-${Date.now()}`, prompt }),
  });
  if (!submit.ok) {
    throw new Error(`ComfyUI /prompt failed with ${submit.status}: ${await submit.text()}`);
  }
  const submitted = await submit.json();
  const promptId = submitted.prompt_id;
  if (!promptId) throw new Error('ComfyUI did not return a prompt_id.');

  console.log(`Queued prompt ${promptId}. Waiting for the image...`);
  const deadline = Date.now() + args.timeout * 60 * 1000;
  const dirs = outputDirectories(config.ComfyUI);
  while (Date.now() < deadline) {
    await new Promise(resolve => setTimeout(resolve, 1500));
    const historyResponse = await fetch(`${baseUrl}/history/${encodeURIComponent(promptId)}`);
    if (!historyResponse.ok) continue;
    const history = await historyResponse.json();
    const entry = history[promptId];
    if (!entry) continue;
    if (entry.status && entry.status.status_str === 'error') {
      throw new Error(`ComfyUI prompt ${promptId} failed: ${JSON.stringify(entry.status)}`);
    }
    for (const nodeOutput of Object.values(entry.outputs || {})) {
      const image = nodeOutput.images && nodeOutput.images[0];
      if (!image) continue;
      for (const dir of dirs) {
        const candidate = path.join(dir, image.subfolder || '', image.filename);
        if (image.filename.startsWith(token) && fs.existsSync(candidate)) {
          fs.mkdirSync(path.dirname(path.resolve(args.output)), { recursive: true });
          fs.copyFileSync(candidate, args.output);
          console.log(`MINIMAP_IMAGE=${path.resolve(args.output)}`);
          console.log(`SEED=${args.seed}`);
          return;
        }
      }
    }
  }
  throw new Error(`Timed out after ${args.timeout} minutes waiting for ComfyUI output.`);
}

main().catch(error => {
  console.error(`Error: ${error.message}`);
  process.exit(1);
});
