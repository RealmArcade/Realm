import sys
from pathlib import Path

from huggingface_hub import hf_hub_download, snapshot_download

MODEL_FILES = [
    "experiments/articulation_xl_quantization_256_token_4/grpo_1400.ckpt",
    "experiments/skin_vae_2_10_32768/last.ckpt",
]


def download(repo_dir: str, model_repo: str, model_revision: str, llm_repo: str, llm_revision: str):
    root = Path(repo_dir)
    for name in MODEL_FILES:
        target = root / name
        if target.exists():
            print(f"[SkinTokens] {name} already present")
            continue
        hf_hub_download(repo_id=model_repo, revision=model_revision, filename=name, local_dir=str(root))
        print(f"[SkinTokens] downloaded {name}")

    llm_dir = root / "models" / "Qwen3-0.6B"
    if not (llm_dir / "config.json").exists():
        snapshot_download(
            repo_id=llm_repo,
            revision=llm_revision,
            local_dir=str(llm_dir),
            allow_patterns=["*.json", "*.txt", "*.model", "*.py"],
        )
        print("[SkinTokens] downloaded Qwen3-0.6B config")


if __name__ == "__main__":
    if len(sys.argv) < 6:
        print("Usage: download_skintokens.py <repo_dir> <model_repo> <model_revision> <llm_repo> <llm_revision>")
        sys.exit(1)
    download(sys.argv[1], sys.argv[2], sys.argv[3], sys.argv[4], sys.argv[5])
