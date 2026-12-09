// Reading an existing texture back into the dialog from the map's typed metadata.

using System.IO;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Realm.Client.Core;
using Realm.Client.Services;
using Realm.Shared.Metadata;

namespace Realm.Client.UI.MapEditor;

public partial class TerrainTextureEditDialog
{
	private void LoadMetadataProperties()
	{
		string wsPath = MapWorkspaceService.GetActiveWorkspacePath();
		if (string.IsNullOrEmpty(wsPath)) return;
		if (!GameContext.MetadataService.TryLoadMetadata(wsPath, out var metaRoot) || metaRoot == null) return;

		var existingTex = metaRoot.GetTerrainTexture(_textureFileName) ?? metaRoot.GetTerrainTexture(_slug);
		if (existingTex == null) return;

		ApplyMetadataBasicProps(existingTex);
		ApplyMetadataScaleProps(existingTex);
		ApplyMetadataMiscProps(existingTex);

		LoadMetadataBombingRules(existingTex);
	}

	private void ApplyMetadataBasicProps(TextureMetadata existingTex)
	{
		_swatchIndex = existingTex.SwatchIndex;
		if (!string.IsNullOrEmpty(existingTex.TexturePath)) _rtexAsset = Path.GetFileName(existingTex.TexturePath);
		if (existingTex.Brightness > 0.0001f) _brightness = existingTex.Brightness;
		if (!string.IsNullOrEmpty(existingTex.Tint) && Color.HtmlIsValid(existingTex.Tint)) _tint = Color.FromHtml(existingTex.Tint);
	}

	private void ApplyMetadataScaleProps(TextureMetadata existingTex)
	{
		if (existingTex.RoughnessScale > 0.0001f) _roughnessScale = existingTex.RoughnessScale;
		if (existingTex.NormalScale >= 0.0f) _normalScale = existingTex.NormalScale;
		if (existingTex.HeightScale > 0.0001f) _heightScale = existingTex.HeightScale;
		_grassBladeHeight = existingTex.GrassBladeHeight;
		_heightOffset = existingTex.HeightOffset;
		if (existingTex.CrevicePower > 0.0001f) _crevicePower = existingTex.CrevicePower;
	}

	private void ApplyMetadataMiscProps(TextureMetadata existingTex)
	{
		if (!string.IsNullOrEmpty(existingTex.TileMode)) _tileMode = existingTex.TileMode;
		if (existingTex.UvScale > 0.0001f) _uvScale = existingTex.UvScale;
		if (existingTex.StochasticTileSize > 0.0001f) _stochasticTileSize = existingTex.StochasticTileSize;
		if (existingTex.CrossFade >= 0.0f) _crossFade = existingTex.CrossFade;
		_defaultPathingCode = existingTex.DefaultPathingCode;
	}

	private void LoadMetadataBombingRules(TextureMetadata existingTex)
	{
		if (existingTex.DecalBombingRules != null)
		{
			_decalRules = new List<ProceduralBombingDecalRule>(existingTex.DecalBombingRules.Select(r => r.Clone()));
		}

		if (existingTex.VfxBombingRules != null)
		{
			_vfxRules = new List<ProceduralBombingVfxRule>(existingTex.VfxBombingRules.Select(r => r.Clone()));
		}
	}
}
