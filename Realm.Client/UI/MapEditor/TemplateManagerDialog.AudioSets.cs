using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using Realm.Client.Core;
using Realm.Client.Services;
using Realm.Shared.Audio;

namespace Realm.Client.UI.MapEditor;

public partial class TemplateManagerDialog
{
	private string _previewAudioSetPath = string.Empty;

	private List<ObjectItemInfo> GetAudioSetsInfo(MapMetadata? meta)
	{
		var list = new List<ObjectItemInfo>();
		string wsPath = MapWorkspaceService.GetActiveWorkspacePath();
		if (string.IsNullOrWhiteSpace(wsPath)) return list;
		string sfxDirectory = Path.Combine(wsPath, "Assets", "audio", "sfx");
		if (!Directory.Exists(sfxDirectory)) return list;
		foreach (string file in Directory.EnumerateFiles(sfxDirectory, "*.raud"))
		{
			AudioSetSnapshot? snapshot = AudioSetService.LoadFile(file);
			string kind = snapshot?.Document.ArchiveKind.ToString() ?? "Audio";
			int clipCount = snapshot?.Document.Clips.Count ?? 0;
			string description = snapshot?.Document.VoiceProfile is { } profile && !string.IsNullOrWhiteSpace(profile.Instruction)
				? profile.Instruction
				: kind;
			list.Add(new ObjectItemInfo
			{
				Category = "audiosets",
				TemplateID = $"Assets/audio/sfx/{Path.GetFileName(file)}",
				Name = Path.GetFileName(file),
				Description = $"{kind} | {clipCount} clips | {description}",
				ModelPath = file
			});
		}
		list.Sort((left, right) => string.Compare(left.Name, right.Name, StringComparison.OrdinalIgnoreCase));
		return list;
	}

	private void OpenAudioSetEditDialog(ObjectItemInfo item)
	{
		_audioSetDialog.OpenForSet(item.TemplateID);
	}

	private void OpenNewAudioSetDialog()
	{
		_audioSetDialog.OpenDialog();
	}

	private void LoadAudioSetPreview(ObjectItemInfo item)
	{
		PreviewSubViewport.GetParent<Control>().Visible = false;
		_preview2DContainer.Visible = false;
		_previewAudioContainer.Visible = true;
		_audioPlayer.Stop();
		_audioPlayer.Stream = null;
		_btnAudioPlay.Text = $"{UnicodeIcons.PLAY} " + TranslationServer.Translate("Play");
		_previewAudioSetPath = item.ModelPath ?? string.Empty;
		AudioSetSnapshot? snapshot = File.Exists(_previewAudioSetPath) ? AudioSetService.LoadFile(_previewAudioSetPath) : null;
		if (snapshot == null || snapshot.Document.Clips.Count == 0)
		{
			_lblAudioInfo.Text = string.Format(TranslationServer.Translate("{0} — no clips"), item.Name);
			return;
		}
		AudioClipRecord firstClip = snapshot.Document.Clips[0];
		_audioPlayer.Stream = GameContext.AudioService?.LoadVoiceClipStream(_previewAudioSetPath, firstClip.Entry);
		string profile = snapshot.Document.VoiceProfile != null
			? string.Format(TranslationServer.Translate("Voice profile {0}"), snapshot.Document.VoiceProfile.ProfileId)
			: snapshot.Document.ArchiveKind.ToString();
		_lblAudioInfo.Text = string.Format(TranslationServer.Translate("{0} — {1} clips — {2}"), item.Name, snapshot.Document.Clips.Count, profile);
	}
}
