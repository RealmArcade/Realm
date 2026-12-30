using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Realm.Shared.Generation.Workflows;

namespace Realm.Shared.Generation;

public readonly record struct GpuMemoryUsage(int DedicatedMegabytes, int SharedMegabytes)
{
	public int TotalMegabytes => DedicatedMegabytes + SharedMegabytes;
}

public static class GpuMemoryDetector
{
	private const uint PdhFmtDouble = 0x00000200;
	private const uint PdhMoreData = 0x800007D2;

	private static readonly object CacheSyncRoot = new();
	private static int? _cachedTotalVramMegabytes;
	private static bool _totalVramLoaded;
	private static GpuMemoryUsage? _cachedMemoryUsage;
	private static Task? _refreshTask;
	private static long _lastRefreshTicks;

	private static readonly Guid DxgiFactory1Id = new("770aae78-f26f-4dba-a829-253c83d1b387");

	private static readonly int ItemSize = Marshal.SizeOf<PdhCounterValueItem>();

	public static int? GetTotalVramMegabytes()
	{
		lock (CacheSyncRoot)
		{
			if (_totalVramLoaded) return _cachedTotalVramMegabytes;
		}

		int? detectedMegabytes = DetectTotalVramMegabytes();
		lock (CacheSyncRoot)
		{
			if (!_totalVramLoaded)
			{
				_cachedTotalVramMegabytes = detectedMegabytes;
				_totalVramLoaded = true;
			}
			return _cachedTotalVramMegabytes;
		}
	}

	public static int? TryGetTotalVramMegabytes()
	{
		RequestBackgroundRefresh();
		lock (CacheSyncRoot)
		{
			return _totalVramLoaded ? _cachedTotalVramMegabytes : null;
		}
	}

	public static GpuMemoryUsage? TryGetCurrentMemoryUsage()
	{
		RequestBackgroundRefresh();
		lock (CacheSyncRoot)
		{
			return _cachedMemoryUsage;
		}
	}

	public static void RequestBackgroundRefresh()
	{
		lock (CacheSyncRoot)
		{
			if (_refreshTask is { IsCompleted: false }) return;
			if (_lastRefreshTicks != 0 && Environment.TickCount64 - _lastRefreshTicks < 1000) return;
			_refreshTask = Task.Run(RefreshCachedReadings);
		}
	}

	private static void RefreshCachedReadings()
	{
		bool needsTotalVram;
		lock (CacheSyncRoot)
		{
			needsTotalVram = !_totalVramLoaded;
		}

		int? detectedTotalVram = needsTotalVram ? DetectTotalVramMegabytes() : null;
		GpuMemoryUsage? currentUsage = GetCurrentMemoryUsage();
		lock (CacheSyncRoot)
		{
			if (needsTotalVram && !_totalVramLoaded)
			{
				_cachedTotalVramMegabytes = detectedTotalVram;
				_totalVramLoaded = true;
			}
			_cachedMemoryUsage = currentUsage;
			_lastRefreshTicks = Environment.TickCount64;
		}
	}

	public static GpuMemoryUsage? GetCurrentMemoryUsage()
	{
		if (OperatingSystem.IsWindows())
		{
			GpuMemoryUsage? windowsUsage = DetectWindowsGpuMemoryUsage();
			if (windowsUsage.HasValue) return windowsUsage;
		}

		GpuMemoryUsage? nvidiaUsage = DetectNvidiaMemoryUsage();
		if (nvidiaUsage.HasValue) return nvidiaUsage;

		return DetectAmdMemoryUsage();
	}

	private static GpuMemoryUsage? DetectNvidiaMemoryUsage()
	{
		string? output = RunCapture("nvidia-smi", ["--query-gpu=memory.used", "--format=csv,noheader,nounits"], 5000);
		if (string.IsNullOrWhiteSpace(output)) return null;

		int maximumMegabytes = 0;
		foreach (string line in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
		{
			if (int.TryParse(line, NumberStyles.Integer, CultureInfo.InvariantCulture, out int megabytes) && megabytes > maximumMegabytes)
			{
				maximumMegabytes = megabytes;
			}
		}

		return maximumMegabytes > 0 ? new GpuMemoryUsage(maximumMegabytes, 0) : null;
	}

	private static GpuMemoryUsage? DetectAmdMemoryUsage()
	{
		if (!OperatingSystem.IsLinux() && !OperatingSystem.IsWindows()) return null;
		string? output = RunCapture("rocm-smi", ["--showmeminfo", "vram"], 5000);
		if (string.IsNullOrWhiteSpace(output)) return null;

		long maximumBytes = 0;
		foreach (string line in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
		{
			if (!line.Contains("VRAM Total Used Memory", StringComparison.OrdinalIgnoreCase)) continue;
			Match match = Regex.Match(line, @"(\d{6,})");
			if (!match.Success) continue;
			if (long.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long bytes) && bytes > maximumBytes)
			{
				maximumBytes = bytes;
			}
		}

		return maximumBytes > 0 ? new GpuMemoryUsage((int)Math.Round(maximumBytes / (1024.0 * 1024.0)), 0) : null;
	}

	private static GpuMemoryUsage? DetectWindowsGpuMemoryUsage()
	{
		Dictionary<string, double>? dedicatedValues = QueryWindowsCounterArray(@"\GPU Adapter Memory(*)\Dedicated Usage");
		if (dedicatedValues == null || dedicatedValues.Count == 0) return null;
		Dictionary<string, double>? sharedValues = QueryWindowsCounterArray(@"\GPU Adapter Memory(*)\Shared Usage");
		if (sharedValues == null) return null;

		WindowsAdapterLuid? primaryAdapter = DetectWindowsPrimaryAdapterLuid();
		if (primaryAdapter.HasValue)
		{
			string luidPrefix = $"luid_0x{primaryAdapter.Value.HighPart:X8}_0x{primaryAdapter.Value.LowPart:X8}";
			double dedicatedBytes = SumMatchingWindowsCounterValues(dedicatedValues, luidPrefix);
			double sharedBytes = SumMatchingWindowsCounterValues(sharedValues, luidPrefix);
			if (dedicatedBytes > 0.0 || sharedBytes > 0.0)
			{
				return CreateWindowsMemoryUsage(dedicatedBytes, sharedBytes);
			}
		}

		double allDedicatedBytes = dedicatedValues.Values.Sum();
		double allSharedBytes = sharedValues.Values.Sum();
		return allDedicatedBytes > 0.0 || allSharedBytes > 0.0
			? CreateWindowsMemoryUsage(allDedicatedBytes, allSharedBytes)
			: null;
	}

	private static GpuMemoryUsage CreateWindowsMemoryUsage(double dedicatedBytes, double sharedBytes)
	{
		int dedicatedMegabytes = (int)Math.Round(dedicatedBytes / (1024.0 * 1024.0));
		int sharedMegabytes = (int)Math.Round(sharedBytes / (1024.0 * 1024.0));
		return new GpuMemoryUsage(dedicatedMegabytes, sharedMegabytes);
	}

	private static double SumMatchingWindowsCounterValues(Dictionary<string, double> values, string instancePrefix)
	{
		double sum = 0.0;
		foreach (KeyValuePair<string, double> pair in values)
		{
			if (pair.Key.StartsWith(instancePrefix, StringComparison.OrdinalIgnoreCase))
			{
				sum += pair.Value;
			}
		}
		return sum;
	}

	private static Dictionary<string, double>? QueryWindowsCounterArray(string counterPath)
	{
		if (PdhOpenQueryW(null, IntPtr.Zero, out IntPtr query) != 0) return null;
		try
		{
			if (PdhAddEnglishCounterW(query, counterPath, IntPtr.Zero, out IntPtr counter) != 0) return null;
			if (PdhCollectQueryData(query) != 0) return null;
			return ReadCounterArray(counter);
		}
		finally
		{
			PdhCloseQuery(query);
		}
	}

	private static Dictionary<string, double>? ReadCounterArray(IntPtr counter)
	{
		uint bufferSize = 0;
		uint itemCount = 0;
		uint status = PdhGetFormattedCounterArrayW(counter, PdhFmtDouble, ref bufferSize, ref itemCount, IntPtr.Zero);
		if (status != PdhMoreData && status != 0) return null;
		if (bufferSize == 0 || itemCount == 0) return new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

		IntPtr buffer = Marshal.AllocHGlobal((int)bufferSize);
		try
		{
			status = PdhGetFormattedCounterArrayW(counter, PdhFmtDouble, ref bufferSize, ref itemCount, buffer);
			if (status != 0) return null;

			var values = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
			for (uint index = 0; index < itemCount; index++)
			{
				IntPtr itemPointer = IntPtr.Add(buffer, (int)(index * ItemSize));
				PdhCounterValueItem item = Marshal.PtrToStructure<PdhCounterValueItem>(itemPointer);
				if (item.Name == IntPtr.Zero) continue;
				if (item.Status != 0 && item.Status != 1) continue;
				string? name = Marshal.PtrToStringUni(item.Name);
				if (string.IsNullOrEmpty(name)) continue;
				values[name] = item.DoubleValue;
			}
			return values;
		}
		finally
		{
			Marshal.FreeHGlobal(buffer);
		}
	}

	private static unsafe WindowsAdapterLuid? DetectWindowsPrimaryAdapterLuid()
	{
		Guid factoryId = DxgiFactory1Id;
		if (CreateDXGIFactory1(ref factoryId, out IntPtr factory) != 0 || factory == IntPtr.Zero) return null;
		void** factoryVtable = *(void***)factory;
		var releaseFactory = (delegate* unmanaged[Stdcall]<IntPtr, uint>)factoryVtable[2];
		var enumAdapters1 = (delegate* unmanaged[Stdcall]<IntPtr, uint, out IntPtr, int>)factoryVtable[12];
		nuint maximumDedicatedBytes = 0;
		WindowsAdapterLuid? selected = null;
		try
		{
			uint adapterIndex = 0;
			while (enumAdapters1(factory, adapterIndex, out IntPtr adapter) == 0 && adapter != IntPtr.Zero)
			{
				try
				{
					void** adapterVtable = *(void***)adapter;
					var getDesc1 = (delegate* unmanaged[Stdcall]<IntPtr, out WindowsDxgiAdapterDesc1, int>)adapterVtable[10];
					var releaseAdapter = (delegate* unmanaged[Stdcall]<IntPtr, uint>)adapterVtable[2];
					try
					{
						if (getDesc1(adapter, out WindowsDxgiAdapterDesc1 descriptor) == 0
							&& (descriptor.Flags & 2) == 0
							&& descriptor.DedicatedVideoMemory > maximumDedicatedBytes)
						{
							maximumDedicatedBytes = descriptor.DedicatedVideoMemory;
							selected = new WindowsAdapterLuid((uint)(descriptor.AdapterLuid & 0xFFFFFFFFL), (int)(descriptor.AdapterLuid >> 32));
						}
					}
					finally
					{
						releaseAdapter(adapter);
					}
				}
				catch
				{
				}
				adapterIndex++;
			}
		}
		finally
		{
			releaseFactory(factory);
		}
		return selected;
	}

	public static int? DetectTotalVramMegabytes()
	{
		string? overrideValue = Environment.GetEnvironmentVariable("REALM_GPU_VRAM_MB");
		if (int.TryParse(overrideValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out int overrideMegabytes) && overrideMegabytes > 0)
		{
			return overrideMegabytes;
		}

		int? nvidiaMegabytes = DetectNvidiaVramMegabytes();
		if (nvidiaMegabytes.HasValue) return nvidiaMegabytes;

		int? amdMegabytes = DetectAmdVramMegabytes();
		if (amdMegabytes.HasValue) return amdMegabytes;

		if (OperatingSystem.IsMacOS())
		{
			int? appleMegabytes = DetectAppleVramMegabytes();
			if (appleMegabytes.HasValue) return appleMegabytes;
		}

		if (OperatingSystem.IsWindows())
		{
			int? windowsMegabytes = DetectWindowsVramMegabytes();
			if (windowsMegabytes.HasValue) return windowsMegabytes;
		}

		return null;
	}

	private static int? DetectNvidiaVramMegabytes()
	{
		string? output = RunCapture("nvidia-smi", ["--query-gpu=memory.total", "--format=csv,noheader,nounits"], 5000);
		if (string.IsNullOrWhiteSpace(output)) return null;

		int maximumMegabytes = 0;
		foreach (string line in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
		{
			if (int.TryParse(line, NumberStyles.Integer, CultureInfo.InvariantCulture, out int megabytes) && megabytes > maximumMegabytes)
			{
				maximumMegabytes = megabytes;
			}
		}

		return maximumMegabytes > 0 ? maximumMegabytes : null;
	}

	private static int? DetectAmdVramMegabytes()
	{
		if (!OperatingSystem.IsLinux() && !OperatingSystem.IsWindows()) return null;
		string? output = RunCapture("rocm-smi", ["--showmeminfo", "vram"], 5000);
		if (string.IsNullOrWhiteSpace(output)) return null;

		long maximumBytes = 0;
		foreach (string line in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
		{
			if (!line.Contains("VRAM Total Memory", StringComparison.OrdinalIgnoreCase)) continue;
			Match match = Regex.Match(line, @"(\d{6,})");
			if (!match.Success) continue;
			if (long.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long bytes) && bytes > maximumBytes)
			{
				maximumBytes = bytes;
			}
		}

		return maximumBytes > 0 ? (int)(maximumBytes / (1024 * 1024)) : null;
	}

	private static int? DetectAppleVramMegabytes()
	{
		string? output = RunCapture("system_profiler", ["SPDisplaysDataType"], 5000);
		if (string.IsNullOrWhiteSpace(output)) return null;

		int maximumMegabytes = 0;
		foreach (string line in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
		{
			if (!line.Contains("VRAM", StringComparison.OrdinalIgnoreCase)) continue;
			Match match = Regex.Match(line, @"(\d+(?:\.\d+)?)\s*(MB|GB)", RegexOptions.IgnoreCase);
			if (!match.Success) continue;
			double value = double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
			bool isGigabytes = match.Groups[2].Value.Equals("GB", StringComparison.OrdinalIgnoreCase);
			int megabytes = (int)Math.Round(isGigabytes ? value * 1024.0 : value);
			if (megabytes > maximumMegabytes) maximumMegabytes = megabytes;
		}

		return maximumMegabytes > 0 ? maximumMegabytes : null;
	}

	private static int? DetectWindowsVramMegabytes()
	{
		const string script = "$keys = Get-ChildItem 'HKLM:\\SYSTEM\\CurrentControlSet\\Control\\Class\\{4d36e968-e325-11ce-bfc1-08002be10318}' -ErrorAction SilentlyContinue; $values = foreach ($key in $keys) { $item = Get-ItemProperty $key.PSPath -ErrorAction SilentlyContinue; $property = $item.PSObject.Properties['HardwareInformation.qwMemorySize']; if ($property -and $property.Value) { [math]::Round([double]$property.Value / 1MB) } }; ($values | Measure-Object -Maximum).Maximum";
		string? output = RunCapture("powershell.exe", ["-NoProfile", "-NonInteractive", "-Command", script], 8000);
		if (string.IsNullOrWhiteSpace(output)) return null;
		string[] lines = output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		int maximumMegabytes = 0;
		foreach (string line in lines)
		{
			if (double.TryParse(line, NumberStyles.Float, CultureInfo.InvariantCulture, out double megabytes) && megabytes > maximumMegabytes)
			{
				maximumMegabytes = (int)Math.Round(megabytes);
			}
		}

		return maximumMegabytes > 0 ? maximumMegabytes : null;
	}

	private readonly record struct WindowsAdapterLuid(uint LowPart, int HighPart);

	[StructLayout(LayoutKind.Explicit, Size = 24)]
	private struct PdhCounterValueItem
	{
		[FieldOffset(0)]
		public IntPtr Name;
		[FieldOffset(8)]
		public uint Status;
		[FieldOffset(16)]
		public double DoubleValue;
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct WindowsDxgiAdapterDesc1
	{
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
		public string Description;
		public uint VendorId;
		public uint DeviceId;
		public uint SubSysId;
		public uint Revision;
		public nuint DedicatedVideoMemory;
		public nuint DedicatedSystemMemory;
		public nuint SharedSystemMemory;
		public long AdapterLuid;
		public uint Flags;
	}

	[DllImport("dxgi.dll", ExactSpelling = true)]
	private static extern int CreateDXGIFactory1(ref Guid riid, out IntPtr ppFactory);

	[DllImport("pdh.dll", EntryPoint = "PdhOpenQueryW", CharSet = CharSet.Unicode, ExactSpelling = true)]
	private static extern uint PdhOpenQueryW(string? szDataSource, IntPtr dwUserData, out IntPtr phQuery);

	[DllImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", CharSet = CharSet.Unicode, ExactSpelling = true)]
	private static extern uint PdhAddEnglishCounterW(IntPtr hQuery, string szFullCounterPath, IntPtr dwUserData, out IntPtr phCounter);

	[DllImport("pdh.dll", ExactSpelling = true)]
	private static extern uint PdhCollectQueryData(IntPtr hQuery);

	[DllImport("pdh.dll", ExactSpelling = true)]
	private static extern uint PdhCloseQuery(IntPtr hQuery);

	[DllImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterArrayW", CharSet = CharSet.Unicode, ExactSpelling = true)]
	private static extern uint PdhGetFormattedCounterArrayW(IntPtr hCounter, uint dwFormat, ref uint lpdwBufferSize, ref uint lpdwItemCount, IntPtr itemBuffer);

	private static string? RunCapture(string fileName, IReadOnlyList<string> arguments, int timeoutMilliseconds)
	{
		try
		{
			var psi = new ProcessStartInfo
			{
				FileName = fileName,
				UseShellExecute = false,
				RedirectStandardOutput = true,
				RedirectStandardError = true,
				CreateNoWindow = true
			};
			foreach (string argument in arguments) psi.ArgumentList.Add(argument);
			using var process = new Process { StartInfo = psi };
			if (!process.Start()) return null;
			string? itemId = AssetWorkflowQueue.CurrentItemId;
			GenerationProcess.RegisterItemProcess(itemId, process);
			try
			{
				Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
				process.ErrorDataReceived += (_, _) => { };
				process.BeginErrorReadLine();
				if (!process.WaitForExit(timeoutMilliseconds))
				{
					try
					{
						process.Kill(true);
					}
					catch
					{
					}
					return null;
				}

				outputTask.Wait(1000);
				return outputTask.IsCompletedSuccessfully ? outputTask.Result : null;
			}
			finally
			{
				GenerationProcess.UnregisterItemProcess(itemId, process);
			}
		}
		catch
		{
			return null;
		}
	}
}
