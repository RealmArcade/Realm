using Godot;

namespace Realm.Client.UI.MapEditor;

public sealed class PublishProgressView
{
	private readonly ProgressBar _progress;
	private readonly Label _status;
	private readonly Button _close;

	public PublishProgressView(ProgressBar progress, Label status, Button close)
	{
		_progress = progress;
		_status = status;
		_close = close;
	}

	public bool IsAlive =>
		GodotObject.IsInstanceValid(_progress) &&
		GodotObject.IsInstanceValid(_status) &&
		GodotObject.IsInstanceValid(_close);

	public void Stage(double value, string text)
	{
		if (!IsAlive) return;
		_progress.Value = value;
		_status.Text = text;
	}

	public void Fail(string text)
	{
		if (!IsAlive) return;
		_progress.Value = 100;
		_status.Text = "❌ " + text;
		_status.AddThemeColorOverride("font_color", new Color(0.95f, 0.3f, 0.3f));
		_close.Visible = true;
	}

	public void Succeed(string text)
	{
		if (!IsAlive) return;
		_progress.Value = 100;
		_status.Text = "✓ " + text;
		_status.AddThemeColorOverride("font_color", new Color(0.3f, 0.9f, 0.3f));
	}
}
