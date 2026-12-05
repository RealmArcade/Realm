using System.Text.Json;
using System.Text.Json.Serialization;
using Realm.Shared.Serialization;

namespace Realm.Shared.Metadata;

[SchemaDescription("The whole authored definition of a map: what it is called, which build and dependencies it expects, and every unit, building, weapon, ability, item and cosmetic template it ships.")]
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public class MapMetadata
{
	[JsonPropertyName("license")]
	[SchemaDescription("The licence the map's content is published under, stored as an exact URL so the same licence text is agreed to by everybody who downloads the map.")]
	[SchemaSensitive]
	public string License { get; set; } = "https://www.realm-game.com/RealmPlatform_UGC_License_v2.txt";

	[JsonPropertyName("GameBuildNumber")]
	[SchemaDescription("The Realm build the map was authored and published against. A lobby only offers the map to a build that matches it exactly.")]
	[SchemaSensitive]
	public string? GameBuildNumber { get; set; }

	[JsonPropertyName("EngineGeneration")]
	[SchemaDescription("The workflow generation this map's data was authored against. A game reads maps of its own generation and upgrades older ones on a private copy, while a newer generation needs a newer game.")]
	[SchemaSensitive]
	public int? EngineGeneration { get; set; }

	[JsonPropertyName("Strings")]
	[SchemaDescription("Text the map writes once and shows in several places, keyed by the token that stands in for it. A description reads \"{{TOWER_WATCHTOWER}}\" and every template that shows that sentence carries the same token, so the wordings cannot drift apart. Keys are data and are not fixed by the model.")]
	public Dictionary<string, string> Strings { get; set; } = new(StringComparer.OrdinalIgnoreCase);

	[JsonPropertyName("MapProperties")]
	[SchemaDescription("Everything the map says about itself to a player: its name, its author, its size, its lighting and the slots it offers.")]
	public MapInfoMetadata MapProperties { get; set; } = new();

	[JsonPropertyName("Templates")]
	[SchemaDescription("Every unit, building, prop, resource, ability, weapon, upgrade, item, consumable, attachment and visual effect the map defines.")]
	public TemplateContainer Templates { get; set; } = new();

	[JsonPropertyName("CombatTuning")]
	[SchemaDescription("Overrides for the combat curve constants the match uses to turn attributes into damage, haste, mitigation and crit chance.")]
	public CombatTuningMetadata? CombatTuning { get; set; }

	[JsonPropertyName("CustomProceduralAnimations")]
	[SchemaDescription("Procedural motion profiles the map adds to the engine's built-in ones, referenced by name from a placeable's procedural animation field.")]
	public List<ProceduralAnimationConfig> CustomProceduralAnimations { get; set; } = new();

	[JsonPropertyName("CustomWaterProfiles")]
	[SchemaDescription("Water profiles the map adds to the engine's built-in ones, referenced by name from a texture's pathing profile.")]
	public List<WaterProfileSaveData> CustomWaterProfiles { get; set; } = new();

	[JsonPropertyName("CustomEnvironmentPresets")]
	[SchemaDescription("Environment presets the map adds to the engine's built-in ones, referenced by name from the default preset field or from a match setting.")]
	public List<EnvironmentPresetConfig> CustomEnvironmentPresets { get; set; } = new();

	[JsonPropertyName("DefaultEnvironmentPreset")]
	[SchemaDescription("The environment preset a match on this map starts with.")]
	[SchemaReference("CustomEnvironmentPresets")]
	public string? DefaultEnvironmentPreset { get; set; }

	[JsonPropertyName("textures")]
	[SchemaDescription("Terrain swatches keyed by the name the map's terrain data and its pathing profiles refer to them by. Keys are data and are not fixed by the model.")]
	public Dictionary<string, TextureMetadata> Textures { get; set; } = new(StringComparer.OrdinalIgnoreCase);

	[JsonPropertyName("decals")]
	[SchemaDescription("Decal templates keyed by the name a texture's bombing rules or a placed decal refers to them by. Keys are data and are not fixed by the model.")]
	public Dictionary<string, DecalMetadata> Decals { get; set; } = new(StringComparer.OrdinalIgnoreCase);

	[JsonPropertyName("vfx_spritesheets")]
	[SchemaDescription("Sprite sheet visual effects keyed by the name a visual effect attachment refers to them by. Keys are data and are not fixed by the model.")]
	public Dictionary<string, VfxMetadata> VfxSpritesheets { get; set; } = new(StringComparer.OrdinalIgnoreCase);

	[JsonPropertyName("noise_textures")]
	[SchemaDescription("Noise textures keyed by the name a shader or weapon effect refers to them by. Keys are data and are not fixed by the model.")]
	public Dictionary<string, TextureMetadata> NoiseTextures { get; set; } = new(StringComparer.OrdinalIgnoreCase);

	[JsonPropertyName("icons")]
	[SchemaDescription("Command card icons keyed by the name a template's icon field refers to them by. Keys are data and are not fixed by the model.")]
	public Dictionary<string, IconMetadata> Icons { get; set; } = new(StringComparer.OrdinalIgnoreCase);

	[JsonPropertyName("skyboxes")]
	[SchemaDescription("Skyboxes keyed by the name a match setting refers to them by. Keys are data and are not fixed by the model.")]
	public Dictionary<string, SkyboxMetadata> Skyboxes { get; set; } = new(StringComparer.OrdinalIgnoreCase);

	[JsonPropertyName("ribbons")]
	[SchemaDescription("Ribbon trail textures keyed by the name a weapon's ribbon field refers to them by. Keys are data and are not fixed by the model.")]
	public Dictionary<string, RibbonMetadata> Ribbons { get; set; } = new(StringComparer.OrdinalIgnoreCase);

	[JsonPropertyName("SpawnShader")]
	[SchemaDescription("Spawn shaders keyed by the name a placeable's spawn shader field refers to them by. Keys are data and are not fixed by the model.")]
	public Dictionary<string, SpawnShaderMetadata> SpawnShaders { get; set; } = new(StringComparer.OrdinalIgnoreCase);

	[JsonPropertyName("gdshader")]
	[SchemaDescription("Shader configurations keyed by the name a weapon or effect refers to them by. Keys are data and are not fixed by the model.")]
	public Dictionary<string, ShaderMetadata> GdShaders { get; set; } = new(StringComparer.OrdinalIgnoreCase);

	[JsonPropertyName("Contributors")]
	[SchemaDescription("Everybody whose work this map carries, gathered from the authors of the assets it ships and of the assets it imported. It is written when the map is signed.")]
	[SchemaDerived("publish")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public List<string>? Contributors { get; set; }

	[JsonPropertyName("Attributions")]
	[SchemaDescription("The same authors ordered by how much of the imported content each one contributed, most first, so the credit a map shows matches what it borrowed. It is written when the map is signed.")]
	[SchemaDerived("publish")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public List<string>? Attributions { get; set; }

	[JsonPropertyName("EngineVersion")]
	[SchemaDescription("The engine binary that published this map, so a reader can tell which build produced the shipped files. It is written when the map is signed.")]
	[SchemaDerived("publish")]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public string? EngineVersion { get; set; }

	[JsonPropertyName("author_key")]
	[SchemaDescription("The public half of the authorship key that signed this map, stored so the claim can be checked against the signature. It is written when the map is signed.")]
	[SchemaDerived("publish")]
	[SchemaSensitive]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public string? AuthorKey { get; set; }

	[JsonPropertyName("signature")]
	[SchemaDescription("The authorship signature over this map's metadata as it stood before signing, base64 encoded. It is written when the map is signed and dropped by every other save, because a save changes the bytes it covers.")]
	[SchemaDerived("publish")]
	[SchemaSensitive]
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public string? Signature { get; set; }

	public UnitMetadata? GetUnit(string objectId) => Templates?.Units?.FirstOrDefault(u => string.Equals(u.TemplateID, objectId, StringComparison.OrdinalIgnoreCase));
	public UnitMetadata? FindUnit(string objectId) => GetUnit(objectId);

	public UnitMetadata? GetBuilding(string objectId) => Templates?.Buildings?.FirstOrDefault(b => string.Equals(b.TemplateID, objectId, StringComparison.OrdinalIgnoreCase));
	public UnitMetadata? FindBuilding(string objectId) => GetBuilding(objectId);

	public PropMetadata? GetProp(string objectId) => Templates?.Props?.FirstOrDefault(p => string.Equals(p.TemplateID, objectId, StringComparison.OrdinalIgnoreCase));
	public PropMetadata? FindProp(string objectId) => GetProp(objectId);

	public ResourceMetadata? GetResource(string objectId) => Templates?.Resources?.FirstOrDefault(r => string.Equals(r.TemplateID, objectId, StringComparison.OrdinalIgnoreCase));
	public ResourceMetadata? FindResource(string objectId) => GetResource(objectId);

	public AbilityMetadata? GetAbility(string objectId) => Templates?.Abilities?.FirstOrDefault(a => string.Equals(a.TemplateID, objectId, StringComparison.OrdinalIgnoreCase));
	public AbilityMetadata? FindAbility(string objectId) => GetAbility(objectId);

	public WeaponMetadata? GetWeapon(string objectId) => Templates?.Weapons?.FirstOrDefault(w => string.Equals(w.TemplateID, objectId, StringComparison.OrdinalIgnoreCase));
	public WeaponMetadata? FindWeapon(string objectId) => GetWeapon(objectId);

	public AttachmentMetadata? GetAttachment(string attachmentId) => Templates?.Attachments?.FirstOrDefault(a => string.Equals(a.AttachmentId, attachmentId, StringComparison.OrdinalIgnoreCase));
	public AttachmentMetadata? FindAttachment(string attachmentId) => GetAttachment(attachmentId);

	public VfxAttachmentConfig? GetVfx(string vfxId) => Templates?.Vfx?.FirstOrDefault(v => string.Equals(v.VfxId, vfxId, StringComparison.OrdinalIgnoreCase));
	public VfxAttachmentConfig? FindVfx(string vfxId) => GetVfx(vfxId);

	public ProceduralAnimationConfig? GetProceduralAnimation(string animId) => CustomProceduralAnimations?.FirstOrDefault(a => string.Equals(a.Id, animId, StringComparison.OrdinalIgnoreCase));
	public ProceduralAnimationConfig? FindProceduralAnimation(string animId) => GetProceduralAnimation(animId);

	public ItemMetadata? GetItem(string objectId) => Templates?.Items?.FirstOrDefault(i => string.Equals(i.TemplateID, objectId, StringComparison.OrdinalIgnoreCase));
	public ItemMetadata? FindItem(string objectId) => GetItem(objectId);

	public UpgradeMetadata? GetUpgrade(string objectId) => Templates?.Upgrades?.FirstOrDefault(u => string.Equals(u.TemplateID, objectId, StringComparison.OrdinalIgnoreCase));
	public UpgradeMetadata? FindUpgrade(string objectId) => GetUpgrade(objectId);

	public EnvironmentPresetConfig? GetEnvironmentPreset(string presetId) => CustomEnvironmentPresets?.FirstOrDefault(p => string.Equals(p.Id, presetId, StringComparison.OrdinalIgnoreCase));
	public EnvironmentPresetConfig? FindEnvironmentPreset(string presetId) => GetEnvironmentPreset(presetId);

	public void AddOrUpdateEnvironmentPreset(EnvironmentPresetConfig preset)
	{
		if (string.IsNullOrWhiteSpace(preset.Id)) return;
		CustomEnvironmentPresets ??= new();
		int idx = CustomEnvironmentPresets.FindIndex(p => string.Equals(p.Id, preset.Id, StringComparison.OrdinalIgnoreCase));
		if (idx >= 0) CustomEnvironmentPresets[idx] = preset;
		else CustomEnvironmentPresets.Add(preset);
	}

	public bool RemoveEnvironmentPreset(string presetId)
	{
		if (CustomEnvironmentPresets == null || string.IsNullOrWhiteSpace(presetId)) return false;
		return CustomEnvironmentPresets.RemoveAll(p => string.Equals(p.Id, presetId, StringComparison.OrdinalIgnoreCase)) > 0;
	}

	public void AddOrUpdateUnit(UnitMetadata unit)
	{
		if (string.IsNullOrWhiteSpace(unit.TemplateID)) return;
		Templates ??= new();
		Templates.Units ??= new();
		int idx = Templates.Units.FindIndex(u => string.Equals(u.TemplateID, unit.TemplateID, StringComparison.OrdinalIgnoreCase));
		if (idx >= 0) Templates.Units[idx] = unit;
		else Templates.Units.Add(unit);
	}

	public bool RemoveUnit(string objectId)
	{
		if (Templates?.Units == null || string.IsNullOrWhiteSpace(objectId)) return false;
		return Templates.Units.RemoveAll(u => string.Equals(u.TemplateID, objectId, StringComparison.OrdinalIgnoreCase)) > 0;
	}

	public void AddOrUpdateBuilding(UnitMetadata building)
	{
		if (string.IsNullOrWhiteSpace(building.TemplateID)) return;
		Templates ??= new();
		Templates.Buildings ??= new();
		int idx = Templates.Buildings.FindIndex(b => string.Equals(b.TemplateID, building.TemplateID, StringComparison.OrdinalIgnoreCase));
		if (idx >= 0) Templates.Buildings[idx] = building;
		else Templates.Buildings.Add(building);
	}

	public bool RemoveBuilding(string objectId)
	{
		if (Templates?.Buildings == null || string.IsNullOrWhiteSpace(objectId)) return false;
		return Templates.Buildings.RemoveAll(b => string.Equals(b.TemplateID, objectId, StringComparison.OrdinalIgnoreCase)) > 0;
	}

	public void AddOrUpdateProp(PropMetadata prop)
	{
		if (string.IsNullOrWhiteSpace(prop.TemplateID)) return;
		Templates ??= new();
		Templates.Props ??= new();
		int idx = Templates.Props.FindIndex(p => string.Equals(p.TemplateID, prop.TemplateID, StringComparison.OrdinalIgnoreCase));
		if (idx >= 0) Templates.Props[idx] = prop;
		else Templates.Props.Add(prop);
	}

	public bool RemoveProp(string objectId)
	{
		if (Templates?.Props == null || string.IsNullOrWhiteSpace(objectId)) return false;
		return Templates.Props.RemoveAll(p => string.Equals(p.TemplateID, objectId, StringComparison.OrdinalIgnoreCase)) > 0;
	}

	public void AddOrUpdateResource(ResourceMetadata resource)
	{
		if (string.IsNullOrWhiteSpace(resource.TemplateID)) return;
		Templates ??= new();
		Templates.Resources ??= new();
		int idx = Templates.Resources.FindIndex(r => string.Equals(r.TemplateID, resource.TemplateID, StringComparison.OrdinalIgnoreCase));
		if (idx >= 0) Templates.Resources[idx] = resource;
		else Templates.Resources.Add(resource);
	}

	public bool RemoveResource(string objectId)
	{
		if (Templates?.Resources == null || string.IsNullOrWhiteSpace(objectId)) return false;
		return Templates.Resources.RemoveAll(r => string.Equals(r.TemplateID, objectId, StringComparison.OrdinalIgnoreCase)) > 0;
	}

	public void AddOrUpdateAbility(AbilityMetadata ability)
	{
		if (string.IsNullOrWhiteSpace(ability.TemplateID)) return;
		Templates ??= new();
		Templates.Abilities ??= new();
		int idx = Templates.Abilities.FindIndex(a => string.Equals(a.TemplateID, ability.TemplateID, StringComparison.OrdinalIgnoreCase));
		if (idx >= 0) Templates.Abilities[idx] = ability;
		else Templates.Abilities.Add(ability);
	}

	public bool RemoveAbility(string objectId)
	{
		if (Templates?.Abilities == null || string.IsNullOrWhiteSpace(objectId)) return false;
		return Templates.Abilities.RemoveAll(a => string.Equals(a.TemplateID, objectId, StringComparison.OrdinalIgnoreCase)) > 0;
	}

	public void AddOrUpdateWeapon(WeaponMetadata weapon)
	{
		if (string.IsNullOrWhiteSpace(weapon.TemplateID)) return;
		Templates ??= new();
		Templates.Weapons ??= new();
		int idx = Templates.Weapons.FindIndex(w => string.Equals(w.TemplateID, weapon.TemplateID, StringComparison.OrdinalIgnoreCase));
		if (idx >= 0) Templates.Weapons[idx] = weapon;
		else Templates.Weapons.Add(weapon);
	}

	public bool RemoveWeapon(string objectId)
	{
		if (Templates?.Weapons == null || string.IsNullOrWhiteSpace(objectId)) return false;
		return Templates.Weapons.RemoveAll(w => string.Equals(w.TemplateID, objectId, StringComparison.OrdinalIgnoreCase)) > 0;
	}

	public void AddOrUpdateAttachment(AttachmentMetadata attachment)
	{
		if (string.IsNullOrWhiteSpace(attachment.AttachmentId)) return;
		Templates ??= new();
		Templates.Attachments ??= new();
		int idx = Templates.Attachments.FindIndex(a => string.Equals(a.AttachmentId, attachment.AttachmentId, StringComparison.OrdinalIgnoreCase));
		if (idx >= 0) Templates.Attachments[idx] = attachment;
		else Templates.Attachments.Add(attachment);
	}

	public bool RemoveAttachment(string attachmentId)
	{
		if (Templates?.Attachments == null || string.IsNullOrWhiteSpace(attachmentId)) return false;
		return Templates.Attachments.RemoveAll(a => string.Equals(a.AttachmentId, attachmentId, StringComparison.OrdinalIgnoreCase)) > 0;
	}

	public void AddOrUpdateVfx(VfxAttachmentConfig vfx)
	{
		if (string.IsNullOrWhiteSpace(vfx.VfxId)) return;
		Templates ??= new();
		Templates.Vfx ??= new();
		int idx = Templates.Vfx.FindIndex(v => string.Equals(v.VfxId, vfx.VfxId, StringComparison.OrdinalIgnoreCase));
		if (idx >= 0) Templates.Vfx[idx] = vfx;
		else Templates.Vfx.Add(vfx);
	}

	public bool RemoveVfx(string vfxId)
	{
		if (Templates?.Vfx == null || string.IsNullOrWhiteSpace(vfxId)) return false;
		return Templates.Vfx.RemoveAll(v => string.Equals(v.VfxId, vfxId, StringComparison.OrdinalIgnoreCase)) > 0;
	}

	public void AddOrUpdateItem(ItemMetadata item)
	{
		if (string.IsNullOrWhiteSpace(item.TemplateID)) return;
		Templates ??= new();
		Templates.Items ??= new();
		int idx = Templates.Items.FindIndex(i => string.Equals(i.TemplateID, item.TemplateID, StringComparison.OrdinalIgnoreCase));
		if (idx >= 0) Templates.Items[idx] = item;
		else Templates.Items.Add(item);
	}

	public void AddOrUpdateConsumable(ItemMetadata consumable)
	{
		if (string.IsNullOrWhiteSpace(consumable.TemplateID)) return;
		Templates ??= new();
		Templates.Consumables ??= new();
		int idx = Templates.Consumables.FindIndex(c => string.Equals(c.TemplateID, consumable.TemplateID, StringComparison.OrdinalIgnoreCase));
		if (idx >= 0) Templates.Consumables[idx] = consumable;
		else Templates.Consumables.Add(consumable);
	}

	public ItemMetadata? GetConsumable(string consumableId)
	{
		if (Templates?.Consumables == null || string.IsNullOrWhiteSpace(consumableId)) return null;

		for (int i = 0; i < Templates.Consumables.Count; i++)
		{
			ItemMetadata consumable = Templates.Consumables[i];
			if (string.Equals(consumable.TemplateID, consumableId, StringComparison.OrdinalIgnoreCase)) return consumable;
		}

		return null;
	}

	public bool RemoveItem(string objectId)
	{
		if (Templates?.Items == null || string.IsNullOrWhiteSpace(objectId)) return false;
		return Templates.Items.RemoveAll(i => string.Equals(i.TemplateID, objectId, StringComparison.OrdinalIgnoreCase)) > 0;
	}

	public void AddOrUpdateUpgrade(UpgradeMetadata upgrade)
	{
		if (string.IsNullOrWhiteSpace(upgrade.TemplateID)) return;
		Templates ??= new();
		Templates.Upgrades ??= new();
		int idx = Templates.Upgrades.FindIndex(u => string.Equals(u.TemplateID, upgrade.TemplateID, StringComparison.OrdinalIgnoreCase));
		if (idx >= 0) Templates.Upgrades[idx] = upgrade;
		else Templates.Upgrades.Add(upgrade);
	}

	public bool RemoveUpgrade(string objectId)
	{
		if (Templates?.Upgrades == null || string.IsNullOrWhiteSpace(objectId)) return false;
		return Templates.Upgrades.RemoveAll(u => string.Equals(u.TemplateID, objectId, StringComparison.OrdinalIgnoreCase)) > 0;
	}

	public WaterProfileSaveData? GetWaterProfile(string id) => CustomWaterProfiles?.FirstOrDefault(w => string.Equals(w.Id, id, StringComparison.OrdinalIgnoreCase));
	public WaterProfileSaveData? GetWaterProfileByIndex(byte index) => CustomWaterProfiles?.FirstOrDefault(w => w.ProfileIndex == index);

	public void AddOrUpdateWaterProfile(WaterProfileSaveData profile)
	{
		if (string.IsNullOrWhiteSpace(profile.Id)) return;
		CustomWaterProfiles ??= new();
		int idx = CustomWaterProfiles.FindIndex(w => string.Equals(w.Id, profile.Id, StringComparison.OrdinalIgnoreCase));
		if (idx >= 0) CustomWaterProfiles[idx] = profile;
		else CustomWaterProfiles.Add(profile);
	}

	public bool RemoveWaterProfile(string id)
	{
		if (CustomWaterProfiles == null || string.IsNullOrWhiteSpace(id)) return false;
		return CustomWaterProfiles.RemoveAll(w => string.Equals(w.Id, id, StringComparison.OrdinalIgnoreCase)) > 0;
	}

	public TextureMetadata? GetTerrainTexture(string swatchOrKey)
	{
		if (Textures == null || string.IsNullOrWhiteSpace(swatchOrKey)) return null;
		if (Textures.TryGetValue(swatchOrKey, out var tex) && tex != null) return tex;
		return FindTextureByCleanName(swatchOrKey);
	}

	private TextureMetadata? FindTextureByCleanName(string swatchOrKey)
	{
		string clean = Path.GetFileNameWithoutExtension(swatchOrKey);
		string normalized = clean.StartsWith("terrain/", StringComparison.OrdinalIgnoreCase) ? clean : $"terrain/{clean}";
		if (Textures!.TryGetValue(normalized, out var tex) && tex != null) return tex;
		return Textures.FirstOrDefault(kvp => IsTextureMatch(kvp, clean)).Value;
	}

	private bool IsTextureMatch(KeyValuePair<string, TextureMetadata> kvp, string clean)
	{
		if (string.Equals(kvp.Key, clean, StringComparison.OrdinalIgnoreCase)) return true;
		if (string.Equals(Path.GetFileNameWithoutExtension(kvp.Key), clean, StringComparison.OrdinalIgnoreCase)) return true;
		return string.Equals(Path.GetFileNameWithoutExtension(kvp.Value.TexturePath ?? ""), clean, StringComparison.OrdinalIgnoreCase);
	}

	public TerrainSwatchProfileData? GetTerrainProfile(string swatchName)
	{
		var tex = GetTerrainTexture(swatchName);
		if (tex == null) return null;
		return new TerrainSwatchProfileData
		{
			DefaultPathingCode = tex.DefaultPathingCode,
			DecalBombingRules = tex.DecalBombingRules,
			VfxBombingRules = tex.VfxBombingRules
		};
	}

	public void AddOrUpdateTerrainProfile(string keyOrSwatch, TerrainSwatchProfileData profile)
	{
		if (string.IsNullOrWhiteSpace(keyOrSwatch)) return;
		Textures ??= new(StringComparer.OrdinalIgnoreCase);
		string clean = Path.GetFileNameWithoutExtension(keyOrSwatch);
		string normalized = clean.StartsWith("terrain/", StringComparison.OrdinalIgnoreCase) ? clean : $"terrain/{clean}";
		if (!Textures.TryGetValue(normalized, out var tex) || tex == null)
		{
			tex = GetTerrainTexture(keyOrSwatch) ?? new TextureMetadata
			{
				TexturePath = keyOrSwatch.EndsWith(".rtex", StringComparison.OrdinalIgnoreCase) ? keyOrSwatch : $"{clean}.rtex",
				TileMode = "Stochastic",
				UvScale = 1.0f,
				Brightness = 1.0f
			};
			Textures[normalized] = tex;
		}

		tex.DefaultPathingCode = profile.DefaultPathingCode;
		tex.DecalBombingRules = profile.DecalBombingRules ?? new();
		tex.VfxBombingRules = profile.VfxBombingRules ?? new();
	}

	public bool RemoveTerrainProfile(string swatchName)
	{
		if (Textures == null || string.IsNullOrWhiteSpace(swatchName)) return false;
		string clean = Path.GetFileNameWithoutExtension(swatchName);
		string normalized = clean.StartsWith("terrain/", StringComparison.OrdinalIgnoreCase) ? clean : $"terrain/{clean}";
		bool removed = Textures.Remove(normalized);
		removed |= Textures.Remove(swatchName);
		removed |= Textures.Remove(clean);
		return removed;
	}

	public bool UpdateUnit(string objectId, Func<UnitMetadata, UnitMetadata> update)
	{
		if (Templates?.Units == null || string.IsNullOrWhiteSpace(objectId)) return false;
		int idx = Templates.Units.FindIndex(u => string.Equals(u.TemplateID, objectId, StringComparison.OrdinalIgnoreCase));
		if (idx >= 0)
		{
			Templates.Units[idx] = update(Templates.Units[idx]);
			return true;
		}

		return false;
	}

	public bool UpdateBuilding(string objectId, Func<UnitMetadata, UnitMetadata> update)
	{
		if (Templates?.Buildings == null || string.IsNullOrWhiteSpace(objectId)) return false;
		int idx = Templates.Buildings.FindIndex(b => string.Equals(b.TemplateID, objectId, StringComparison.OrdinalIgnoreCase));
		if (idx >= 0)
		{
			Templates.Buildings[idx] = update(Templates.Buildings[idx]);
			return true;
		}

		return false;
	}

	public bool UpdateProp(string objectId, Func<PropMetadata, PropMetadata> update)
	{
		if (Templates?.Props == null || string.IsNullOrWhiteSpace(objectId)) return false;
		int idx = Templates.Props.FindIndex(p => string.Equals(p.TemplateID, objectId, StringComparison.OrdinalIgnoreCase));
		if (idx >= 0)
		{
			Templates.Props[idx] = update(Templates.Props[idx]);
			return true;
		}

		return false;
	}

	public bool UpdateResource(string objectId, Func<ResourceMetadata, ResourceMetadata> update)
	{
		if (Templates?.Resources == null || string.IsNullOrWhiteSpace(objectId)) return false;
		int idx = Templates.Resources.FindIndex(r => string.Equals(r.TemplateID, objectId, StringComparison.OrdinalIgnoreCase));
		if (idx >= 0)
		{
			Templates.Resources[idx] = update(Templates.Resources[idx]);
			return true;
		}

		return false;
	}

	public bool UpdateAbility(string objectId, Func<AbilityMetadata, AbilityMetadata> update)
	{
		if (Templates?.Abilities == null || string.IsNullOrWhiteSpace(objectId)) return false;
		int idx = Templates.Abilities.FindIndex(a => string.Equals(a.TemplateID, objectId, StringComparison.OrdinalIgnoreCase));
		if (idx >= 0)
		{
			Templates.Abilities[idx] = update(Templates.Abilities[idx]);
			return true;
		}

		return false;
	}

	public bool UpdateWeapon(string objectId, Func<WeaponMetadata, WeaponMetadata> update)
	{
		if (Templates?.Weapons == null || string.IsNullOrWhiteSpace(objectId)) return false;
		int idx = Templates.Weapons.FindIndex(w => string.Equals(w.TemplateID, objectId, StringComparison.OrdinalIgnoreCase));
		if (idx >= 0)
		{
			Templates.Weapons[idx] = update(Templates.Weapons[idx]);
			return true;
		}

		return false;
	}

	public bool UpdateAttachment(string attachmentId, Func<AttachmentMetadata, AttachmentMetadata> update)
	{
		if (Templates?.Attachments == null || string.IsNullOrWhiteSpace(attachmentId)) return false;
		int idx = Templates.Attachments.FindIndex(a => string.Equals(a.AttachmentId, attachmentId, StringComparison.OrdinalIgnoreCase));
		if (idx >= 0)
		{
			Templates.Attachments[idx] = update(Templates.Attachments[idx]);
			return true;
		}

		return false;
	}

	public bool UpdateVfx(string vfxId, Func<VfxAttachmentConfig, VfxAttachmentConfig> update)
	{
		if (Templates?.Vfx == null || string.IsNullOrWhiteSpace(vfxId)) return false;
		int idx = Templates.Vfx.FindIndex(v => string.Equals(v.VfxId, vfxId, StringComparison.OrdinalIgnoreCase));
		if (idx >= 0)
		{
			Templates.Vfx[idx] = update(Templates.Vfx[idx]);
			return true;
		}

		return false;
	}

	public bool UpdateItem(string objectId, Func<ItemMetadata, ItemMetadata> update)
	{
		if (Templates?.Items == null || string.IsNullOrWhiteSpace(objectId)) return false;
		int idx = Templates.Items.FindIndex(i => string.Equals(i.TemplateID, objectId, StringComparison.OrdinalIgnoreCase));
		if (idx >= 0)
		{
			Templates.Items[idx] = update(Templates.Items[idx]);
			return true;
		}

		return false;
	}

	public bool UpdateUpgrade(string objectId, Func<UpgradeMetadata, UpgradeMetadata> update)
	{
		if (Templates?.Upgrades == null || string.IsNullOrWhiteSpace(objectId)) return false;
		int idx = Templates.Upgrades.FindIndex(u => string.Equals(u.TemplateID, objectId, StringComparison.OrdinalIgnoreCase));
		if (idx >= 0)
		{
			Templates.Upgrades[idx] = update(Templates.Upgrades[idx]);
			return true;
		}

		return false;
	}

	public static string GenerateJsonSchema()
	{
		return RealmJsonSchemaExporter.GenerateJsonSchema(typeof(MapMetadata));
	}
}