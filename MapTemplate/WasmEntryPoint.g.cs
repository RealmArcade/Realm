
#nullable enable

namespace GameClientWorld;

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using Realm.Ecs;
using Realm.MapAPI;

public class WasmRandomProxy
{
    private static WasmRandomProxy? _shared;
    public static WasmRandomProxy Shared => _shared ??= new WasmRandomProxy();

    public WasmRandomProxy()
    {
    }

    public WasmRandomProxy(int seed)
    {
        SeededRandom.Shared.Reset(seed);
    }

    public int Next() => SeededRandom.Shared.Next();
    public int Next(int maxValue) => SeededRandom.Shared.Next(maxValue);
    public int Next(int minValue, int maxValue) => SeededRandom.Shared.Next(minValue, maxValue);
    public int NextInt(int minValueInclusive, int maxValueInclusive) => SeededRandom.Shared.NextInt(minValueInclusive, maxValueInclusive);
    public double NextDouble() => SeededRandom.Shared.NextDouble();
    public float NextSingle() => SeededRandom.Shared.NextSingle();
    public void NextBytes(byte[] buffer) => SeededRandom.Shared.NextBytes(buffer);
    public void NextBytes(Span<byte> buffer) => SeededRandom.Shared.NextBytes(buffer);
    public long NextInt64() => SeededRandom.Shared.NextInt64();
    public long NextInt64(long maxValue) => SeededRandom.Shared.NextInt64(maxValue);
    public long NextInt64(long minValue, long maxValue) => SeededRandom.Shared.NextInt64(minValue, maxValue);
    public void Shuffle<T>(T[] array) => SeededRandom.Shared.Shuffle(array);
    public void Shuffle<T>(Span<T> values) => SeededRandom.Shared.Shuffle(values);
    public T[] GetItems<T>(T[] choices, int length) => SeededRandom.Shared.GetItems(choices, length);
    public T[] GetItems<T>(ReadOnlySpan<T> choices, int length) => SeededRandom.Shared.GetItems(choices, length);
    public void GetItems<T>(ReadOnlySpan<T> choices, Span<T> destination) => SeededRandom.Shared.GetItems(choices, destination);
}

public class WasmEntryPoint
{
    private static IMapScript? _mapScript;
    private static IGameAPI? _gameApi;
    private static ILobbyAPI? _lobbyApi;
    private static nint _startWarningMessagePointer;

    private static unsafe string ReadString(nint ptr, int len)
    {
        if (ptr == IntPtr.Zero || len <= 0) return string.Empty;
        return System.Text.Encoding.UTF8.GetString((byte*)ptr, len);
    }

    private static void EnsureMapScript()
    {
        if (_mapScript != null) return;

        var candidates = new List<Type>();
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            try
            {
                foreach (var type in assembly.GetTypes())
                {
                    if (typeof(IMapScript).IsAssignableFrom(type) && !type.IsInterface && !type.IsAbstract)
                    {
                        candidates.Add(type);
                    }
                }
            }
            catch (Exception ex)
            {
                _gameApi?.BroadcastMessage($"Error loading types from {assembly.GetName().Name}: {ex.Message}");
            }
        }

        _mapScript = SelectEntryScript(candidates);
    }

    private static IMapScript? SelectEntryScript(List<Type> candidates)
    {
        foreach (var type in candidates)
        {
            if (type.Namespace == "Realm.Maps" && type.Name == "MapScript")
            {
                return (IMapScript)Activator.CreateInstance(type)!;
            }
        }

        if (candidates.Count == 1)
        {
            return (IMapScript)Activator.CreateInstance(candidates[0])!;
        }

        if (candidates.Count == 0)
        {
            _gameApi?.BroadcastMessage("Error: No WasmModule class implementing IWasmModule was found in any assembly!");
            return null;
        }

        var names = new System.Text.StringBuilder();
        foreach (var type in candidates)
        {
            if (names.Length > 0) names.Append(", ");
            names.Append(type.FullName);
        }

        _gameApi?.BroadcastMessage($"Error: this map declares more than one script and none of them is Realm.Maps.MapScript, so there is no entry to run: {names}");
        return null;
    }

    [UnmanagedCallersOnly(EntryPoint = "initialize")]
    public static void Initialize()
    {
        try
        {
            SeededRandom.Shared.Reset(EcsSharedMemory.RandomSeed);
            _gameApi = new GameAPI_WasmModule();
            GameAPI.Current = _gameApi;
            _gameApi.BroadcastMessage($"Guest Initialize started with deterministic random seed {SeededRandom.Shared.Seed}");

            EnsureMapScript();

            if (_mapScript != null)
            {
                _mapScript.Initialize(_gameApi);
                _gameApi.BroadcastMessage("Guest WasmModule initialized successfully");
            }
            else
            {
                _gameApi.BroadcastMessage("Error: No WasmModule class implementing IWasmModule was found in any assembly!");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error in initialize: {ex}");
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "update")]
    public static void Update(float delta)
    {
        try
        {
			if (_mapScript != null && _gameApi != null)
                _mapScript.Update(_gameApi, delta);
        }
        catch (Exception ex)
        {
            try
            {
                _gameApi?.BroadcastMessage($"[GUEST UPDATE ERROR] {ex.GetType().Name}: {ex.Message}");
            }
            catch { }
            Console.WriteLine($"Error in update: {ex}");
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "lobby-init")]
    public static int LobbyInit()
    {
        try
        {
            EnsureMapScript();
            if (_mapScript is not ILobbyScript lobbyScript) return 0;

            _lobbyApi = new LobbyAPI_WasmModule();
            lobbyScript.LobbyInitialize(_lobbyApi);
            return 1;
        }
        catch (Exception ex)
        {
            try
            {
                _gameApi?.BroadcastMessage($"[GUEST LOBBY ERROR] {ex.GetType().Name}: {ex.Message}");
            }
            catch { }
            Console.WriteLine($"Error in lobby-init: {ex}");
            return 0;
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "lobby-update")]
    public static void LobbyUpdate(float delta)
    {
        if (_lobbyApi == null || _mapScript is not ILobbyScript lobbyScript) return;

        try
        {
            lobbyScript.LobbyUpdate(_lobbyApi, delta);
        }
        catch (Exception ex)
        {
            try
            {
                _gameApi?.BroadcastMessage($"[GUEST LOBBY ERROR] {ex.GetType().Name}: {ex.Message}");
            }
            catch { }
            Console.WriteLine($"Error in lobby-update: {ex}");
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "lobby-start-warning")]
    public static unsafe long LobbyStartWarning()
    {
        if (_startWarningMessagePointer != IntPtr.Zero)
        {
            NativeMemory.Free((void*)_startWarningMessagePointer);
            _startWarningMessagePointer = IntPtr.Zero;
        }

        if (_lobbyApi == null || _mapScript is not ILobbyScript lobbyScript) return 0;

        try
        {
            if (!lobbyScript.TryGetStartWarning(_lobbyApi, out string message)) return 0;
            if (string.IsNullOrEmpty(message)) return 0;

            int length = System.Text.Encoding.UTF8.GetByteCount(message);
            void* buffer = NativeMemory.Alloc((nuint)length);
            fixed (char* text = message) System.Text.Encoding.UTF8.GetBytes(text, message.Length, (byte*)buffer, length);
            _startWarningMessagePointer = (nint)buffer;

            return ((long)length << 32) | (uint)(int)buffer;
        }
        catch (Exception ex)
        {
            try
            {
                _gameApi?.BroadcastMessage($"[GUEST LOBBY ERROR] {ex.GetType().Name}: {ex.Message}");
            }
            catch { }
            Console.WriteLine($"Error in lobby-start-warning: {ex}");
            return 0;
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "on-bot-custom-action-executed")]
    public static void OnBotCustomActionExecuted(int value, nint text1Ptr, int text1Len, nint text2Ptr, int text2Len, float positionX, float positionY, float positionZ, nint text3Ptr, int text3Len)
    {
        string text1 = ReadString(text1Ptr, text1Len);
        string text2 = ReadString(text2Ptr, text2Len);
        string text3 = ReadString(text3Ptr, text3Len);
        if (_gameApi is GameAPI_WasmModule api) api.TriggerOnBotCustomActionExecuted(value, text1, text2, new Vector3(positionX, positionY, positionZ), text3);
    }

    [UnmanagedCallersOnly(EntryPoint = "on-construction-finished")]
    public static void OnConstructionFinished(int param)
    {
        if (_gameApi is GameAPI_WasmModule api) api.TriggerOnConstructionFinished(param);
    }

    [UnmanagedCallersOnly(EntryPoint = "on-consumable-changed")]
    public static void OnConsumableChanged(int param, nint textPtr, int textLen)
    {
        string text = ReadString(textPtr, textLen);
        if (_gameApi is GameAPI_WasmModule api) api.TriggerOnConsumableChanged(param, text);
    }

    [UnmanagedCallersOnly(EntryPoint = "on-item-sold")]
    public static void OnItemSold(int param, nint textPtr, int textLen)
    {
        string text = ReadString(textPtr, textLen);
        if (_gameApi is GameAPI_WasmModule api) api.TriggerOnItemSold(param, text);
    }

    [UnmanagedCallersOnly(EntryPoint = "on-loot-item-collected")]
    public static void OnLootItemCollected(int param1, int param2)
    {
        if (_gameApi is GameAPI_WasmModule api) api.TriggerOnLootItemCollected(param1, param2);
    }

    [UnmanagedCallersOnly(EntryPoint = "on-move-order-settled")]
    public static void OnMoveOrderSettled(int param, float amount1, float amount2, int value)
    {
        if (_gameApi is GameAPI_WasmModule api) api.TriggerOnMoveOrderSettled(param, amount1, amount2, value);
    }

    [UnmanagedCallersOnly(EntryPoint = "on-player-chat-message")]
    public static void OnPlayerChatMessage(nint textPtr, int textLen, int value)
    {
        string text = ReadString(textPtr, textLen);
        if (_gameApi is GameAPI_WasmModule api) api.TriggerOnPlayerChatMessage(text, value);
    }

    [UnmanagedCallersOnly(EntryPoint = "on-player-left")]
    public static void OnPlayerLeft(int value)
    {
        if (_gameApi is GameAPI_WasmModule api) api.TriggerOnPlayerLeft(value);
    }

    [UnmanagedCallersOnly(EntryPoint = "on-spell-cast")]
    public static void OnSpellCast(int param1, nint textPtr, int textLen, float positionX, float positionY, float positionZ, int param2)
    {
        string text = ReadString(textPtr, textLen);
        if (_gameApi is GameAPI_WasmModule api) api.TriggerOnSpellCast(param1, text, new Vector3(positionX, positionY, positionZ), param2);
    }

    [UnmanagedCallersOnly(EntryPoint = "on-spell-impact")]
    public static void OnSpellImpact(int param, nint textPtr, int textLen, float positionX, float positionY, float positionZ, int value)
    {
        string text = ReadString(textPtr, textLen);
        if (_gameApi is GameAPI_WasmModule api) api.TriggerOnSpellImpact(param, text, new Vector3(positionX, positionY, positionZ), value);
    }

    [UnmanagedCallersOnly(EntryPoint = "on-timer-expired")]
    public static void OnTimerExpired(int value)
    {
        if (_gameApi is GameAPI_WasmModule api) api.TriggerOnTimerExpired(value);
    }

    [UnmanagedCallersOnly(EntryPoint = "on-unit-attacked")]
    public static void OnUnitAttacked(int param1, int param2)
    {
        if (_gameApi is GameAPI_WasmModule api) api.TriggerOnUnitAttacked(param1, param2);
    }

    [UnmanagedCallersOnly(EntryPoint = "on-unit-created")]
    public static void OnUnitCreated(int param)
    {
        if (_gameApi is GameAPI_WasmModule api) api.TriggerOnUnitCreated(param);
    }

    [UnmanagedCallersOnly(EntryPoint = "on-unit-damaged")]
    public static void OnUnitDamaged(int param1, int param2, float amount)
    {
        if (_gameApi is GameAPI_WasmModule api) api.TriggerOnUnitDamaged(param1, param2, amount);
    }

    [UnmanagedCallersOnly(EntryPoint = "on-unit-damaged-before-mitigation")]
    public static void OnUnitDamagedBeforeMitigation(int param1, int param2, float amount)
    {
        if (_gameApi is GameAPI_WasmModule api) api.TriggerOnUnitDamagedBeforeMitigation(param1, param2, amount);
    }

    [UnmanagedCallersOnly(EntryPoint = "on-unit-died")]
    public static void OnUnitDied(int param1, int param2)
    {
        if (_gameApi is GameAPI_WasmModule api) api.TriggerOnUnitDied(param1, param2);
    }

    [UnmanagedCallersOnly(EntryPoint = "on-unit-enter-zone")]
    public static void OnUnitEnterZone(int param, int value)
    {
        if (_gameApi is GameAPI_WasmModule api) api.TriggerOnUnitEnterZone(param, value);
    }

    [UnmanagedCallersOnly(EntryPoint = "on-unit-ordered")]
    public static void OnUnitOrdered(int param, nint textPtr, int textLen, float positionX, float positionY, float positionZ)
    {
        string text = ReadString(textPtr, textLen);
        if (_gameApi is GameAPI_WasmModule api) api.TriggerOnUnitOrdered(param, text, new Vector3(positionX, positionY, positionZ));
    }

    [UnmanagedCallersOnly(EntryPoint = "on-unit-selected")]
    public static void OnUnitSelected(int param)
    {
        if (_gameApi is GameAPI_WasmModule api) api.TriggerOnUnitSelected(param);
    }

    [UnmanagedCallersOnly(EntryPoint = "get_realm_shared_memory_base")]
    public static int GetRealmSharedMemoryBase() => EcsSharedMemory.GetRealmSharedMemoryBase();

    [UnmanagedCallersOnly(EntryPoint = "set_realm_shared_memory_table_directory")]
    public static void SetRealmSharedMemoryTableDirectory(int tableDirectoryGuestOffset) => EcsSharedMemory.SetRealmSharedMemoryTableDirectory(tableDirectoryGuestOffset);

    [UnmanagedCallersOnly(EntryPoint = "set_realm_shared_memory_strides")]
    public static void SetRealmSharedMemoryStrides(int stridesGuestOffset) => EcsSharedMemory.SetRealmSharedMemoryStrides(stridesGuestOffset);

    [UnmanagedCallersOnly(EntryPoint = "cabi_realloc")]
    public static unsafe nint CabiRealloc(nint ptr, int oldSize, int alignment, int newSize)
    {
        if (ptr == IntPtr.Zero)
            return (nint)NativeMemory.Alloc((nuint)newSize);
        return (nint)NativeMemory.Realloc((void*)ptr, (nuint)newSize);
    }
}
