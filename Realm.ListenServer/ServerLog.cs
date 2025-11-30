using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

namespace Realm.ListenServer;

public class ServerLog : IDisposable
{
	private const int MaximumPendingLines = 4096;
	private const int ShutdownJoinMilliseconds = 5000;

	private readonly StreamWriter _writer;
	private readonly BlockingCollection<string> _pendingLines = new(new ConcurrentQueue<string>(), MaximumPendingLines);
	private readonly Thread _writerThread;
	private int _droppedLineCount;
	private bool _disposed;

	public ServerLog(string path)
	{
		string fullPath = Path.GetFullPath(path);
		string? directory = Path.GetDirectoryName(fullPath);
		if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

		_writer = new StreamWriter(new FileStream(fullPath, FileMode.Create, FileAccess.Write, FileShare.Read), new UTF8Encoding(false))
		{
			AutoFlush = true
		};

		_writerThread = new Thread(WritePendingLines)
		{
			IsBackground = true,
			Name = "AuthorityLogWriter"
		};
		_writerThread.Start();
	}

	public int DroppedLineCount => Volatile.Read(ref _droppedLineCount);

	public void Write(string message)
	{
		if (_pendingLines.IsAddingCompleted) return;
		if (!_pendingLines.TryAdd(message)) Interlocked.Increment(ref _droppedLineCount);
	}

	private void WritePendingLines()
	{
		foreach (string message in _pendingLines.GetConsumingEnumerable())
		{
			try
			{
				_writer.WriteLine($"{DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture)} {message}");
			}
			catch (IOException)
			{
				Interlocked.Increment(ref _droppedLineCount);
			}
		}
	}

	public void Dispose()
	{
		if (_disposed) return;
		_disposed = true;

		_pendingLines.CompleteAdding();
		if (_writerThread.IsAlive) _writerThread.Join(ShutdownJoinMilliseconds);
		_writer.Dispose();
		_pendingLines.Dispose();
	}
}
