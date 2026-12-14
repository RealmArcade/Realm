using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Realm.MapAPI;
using Realm.Ecs;
using Realm.Ecs.Services;
using Wasmtime;
using Engine = Wasmtime.Engine;
using FileAccess = System.IO.FileAccess;

namespace Realm.ListenServer;

public partial class WasmScriptHost : IWasmRuntime, IWasmEvaluationEngine, IDisposable
	{
	private void RunWatchdog(object? state)
	{
		lock (_watchdogGate)
		{
			if (_watchdogStopped) return;

			long start = Interlocked.Read(ref _executingStartTimestamp);
			int timeout = Volatile.Read(ref _executingTimeoutMs);
			if (start == 0 || timeout <= 0) return;

			double elapsedMs = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
			if (elapsedMs <= timeout) return;

			_engine.IncrementEpoch();
		}
	}

	public void Dispose()
	{
		if (_cachedApi != null)
		{
			_cachedApi.OnPlayerChatMessage -= HandleDebugChatCommand;
		}
		if (_simulation!.EvaluationEngine == this)
		{
			_simulation.EvaluationEngine = null;
		}
		_formulaFuncCache.Clear();
		FlushWasiLogFile();
		UnsubscribeAutoEvents();

		lock (_watchdogGate)
		{
			_watchdogStopped = true;
		}
		_watchdogTimer?.Dispose();
		_store.Dispose();
		_module.Dispose();
		_engine.Dispose();
		if (!string.IsNullOrEmpty(_wasiLogPath) && File.Exists(_wasiLogPath))
		{
			try
			{
				File.Delete(_wasiLogPath);
			}
			catch
			{
			}
		}
	}
}
