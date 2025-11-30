using System;
using System.Threading;

namespace Realm.ListenServer;

public class PublishLaneWorkers : IDisposable
{
	private const int JoinReportMilliseconds = 500;

	private readonly object _gate = new();

	private readonly Thread[] _threads;

	private readonly CountdownEvent _finished;

	private Action<int>? _laneAction;
	private int _lanesToRun;
	private int _generation;
	private bool _disposed;

	private Exception? _forkFailure;
	private int _failedLane = -1;

	public PublishLaneWorkers(int laneCount, string threadNamePrefix)
	{
		_threads = new Thread[laneCount];
		_finished = new CountdownEvent(1);

		for (int index = 0; index < laneCount; index++)
		{
			var thread = new Thread(RunLaneOnOwnedThread)
			{
				IsBackground = true,
				Name = $"{threadNamePrefix} {index}"
			};

			_threads[index] = thread;
			thread.Start(index);
		}
	}

	public Action<string>? Report { get; set; }

	public int LaneCount => _threads.Length;

	public bool DescribeInParallel(int laneCount, Action<int> laneAction)
	{
		int lanes = Math.Min(laneCount, _threads.Length);
		if (lanes <= 1)
		{
			laneAction(0);
			return true;
		}

		_forkFailure = null;
		_failedLane = -1;
		_finished.Reset(lanes);

		lock (_gate)
		{
			_laneAction = laneAction;
			_lanesToRun = lanes;
			_generation++;
			Monitor.PulseAll(_gate);
		}

		while (!_finished.Wait(JoinReportMilliseconds))
		{
			Report?.Invoke($"the publish lanes have not joined after {JoinReportMilliseconds} ms on a fork that described {lanes} peer(s); this tick is held until they finish, so no description is being written under it");
		}

		Exception? failure = _forkFailure;
		if (failure == null) return true;

		Report?.Invoke($"publish lane {_failedLane} failed while describing its peers: {failure}");
		_forkFailure = null;
		_failedLane = -1;
		return false;
	}

	private void RunLaneOnOwnedThread(object? state)
	{
		int laneIndex = (int)state!;
		int describedGeneration = 0;

		while (true)
		{
			Action<int> laneAction;

			lock (_gate)
			{
				while (_generation == describedGeneration && !_disposed) Monitor.Wait(_gate);
				if (_disposed) return;

				describedGeneration = _generation;

				if (laneIndex >= _lanesToRun) continue;

				laneAction = _laneAction!;
			}

			try
			{
				laneAction(laneIndex);
			}
			catch (Exception exception)
			{
				RecordFailure(laneIndex, exception);
			}
			finally
			{
				_finished.Signal();
			}
		}
	}

	private void RecordFailure(int laneIndex, Exception exception)
	{
		if (Interlocked.CompareExchange(ref _forkFailure, exception, null) != null) return;

		_failedLane = laneIndex;
	}

	public void Dispose()
	{
		if (_disposed) return;

		lock (_gate)
		{
			_disposed = true;
			Monitor.PulseAll(_gate);
		}

		for (int index = 0; index < _threads.Length; index++)
		{
			if (_threads[index].Join(JoinReportMilliseconds)) continue;

			Report?.Invoke($"publish lane {index} did not stop within {JoinReportMilliseconds} ms of the match ending");
		}

		_finished.Dispose();
	}
}
