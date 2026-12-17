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
	public bool RunLobbyInit()
	{
		LobbyInitHandled = false;
		if (IsFaulted || _lobbyInit == null) return false;

		bool handled = ExecuteGuardedFunc(() => _lobbyInit.Invoke() != 0, false, "lobby-init()", timeoutMs: 30000);
		LobbyInitHandled = handled;
		LogToConsole(handled
			? "[WASM RUNTIME] The map script took over its lobby's roster."
			: "[WASM RUNTIME] The map script left its lobby's roster to the authority's own rules.");
		return handled;
	}

	public void RunLobbyUpdate(float deltaSeconds)
	{
		if (!LobbyInitHandled || IsFaulted || _lobbyUpdate == null) return;

		ExecuteGuardedAction(() => _lobbyUpdate.Invoke(deltaSeconds), "lobby-update()");
	}

	public bool TryGetLobbyStartWarning(out string message)
	{
		message = string.Empty;
		if (!LobbyInitHandled || IsFaulted || _lobbyStartWarning == null) return false;

		long packed = ExecuteGuardedFunc(() => _lobbyStartWarning.Invoke(), 0L, "lobby-start-warning()");
		int length = (int)(packed >> 32);
		int address = unchecked((int)(packed & 0xFFFFFFFFL));
		if (length <= 0 || address <= 0) return false;

		var memory = _instance.GetMemory("memory");
		if (memory == null) return false;
		if ((long)address + length > memory.GetLength()) return false;

		message = memory.ReadString(address, length, Encoding.UTF8);
		return message.Length > 0;
	}

	public readonly struct ApiProfileScope : IDisposable
	{
		private readonly WasmScriptHost? _runtime;
		private readonly int _methodIndex;
		private readonly long _startTimestamp;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public ApiProfileScope(WasmScriptHost runtime, int methodIndex)
		{
			_runtime = runtime;
			_methodIndex = methodIndex;
			_startTimestamp = Stopwatch.GetTimestamp();
			runtime._apiCallCountsPerTick[methodIndex]++;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public void Dispose()
		{
			if (_runtime != null)
			{
				_runtime._apiCallTicksPerTick[_methodIndex] += Stopwatch.GetTimestamp() - _startTimestamp;
			}
		}
	}
}
