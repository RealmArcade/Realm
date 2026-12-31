using System;
using System.Collections.Generic;

namespace Realm.EditorAPI;

/// <summary>
/// Provides domain service capabilities for map editing operations.
/// </summary>
public partial interface IEditorAPI
{
	/// <summary>
	/// Creates or updates a named map coordinate trigger region with grid extents.
	/// </summary>
	/// <param name="name">Unique name identifier of the coordinate.</param>
	/// <param name="minCellX">West grid cell coordinate boundary.</param>
	/// <param name="minCellZ">South grid cell coordinate boundary.</param>
	/// <param name="maxCellX">East grid cell coordinate boundary.</param>
	/// <param name="maxCellZ">North grid cell coordinate boundary.</param>
	/// <returns>True if coordinate was successfully created or updated; otherwise false.</returns>
	bool CommitCoordinate(string name, int minCellX, int minCellZ, int maxCellX, int maxCellZ);

	/// <summary>
	/// Deletes a named map coordinate trigger region by name.
	/// </summary>
	/// <param name="name">Unique name identifier of the coordinate to delete.</param>
	/// <returns>True if the coordinate existed and was deleted; otherwise false.</returns>
	bool DeleteCoordinate(string name);

	/// <summary>
	/// Selects a named map coordinate trigger region and highlights its outline on the terrain.
	/// </summary>
	/// <param name="name">Unique name identifier of the coordinate to select, or empty string to clear selection.</param>
	void SelectCoordinate(string name);

	/// <summary>
	/// Seats a player in a named coordinate, which is where that seat begins a match on this board.
	/// </summary>
	/// <remarks>
	/// An anchor is a region, not a spot: the board states the coordinate a seat starts inside and the authority picks a
	/// point within it when the match begins, so one board can seat players where their ground is and never twice on the
	/// same step. The editor keeps one anchor per player, so seating a player who already has one moves it rather than
	/// adding a second. Anchors are written to the board's terrain file beside its coordinates, which is where the
	/// authority reads them and where a rules script finds them through <c>IGameAPI.GetSpawnAnchor</c>.
	/// </remarks>
	/// <param name="player">The zero-based player index the anchor seats, as the board's placement player picker states it.</param>
	/// <param name="coordinateName">The name of an authored coordinate, or empty to remove the player's anchor.</param>
	/// <returns>A result stating whether the anchor was placed, and why not when it was not.</returns>
	EditorOperationResult CommitSpawnAnchor(int player, string coordinateName);

	/// <summary>
	/// Removes the spawn anchor of a player, so that player is not seated in a coordinate of this board.
	/// </summary>
	/// <param name="player">The player whose anchor is removed.</param>
	/// <returns>A result stating whether an anchor was removed, and why not when it was not.</returns>
	EditorOperationResult DeleteSpawnAnchor(int player);

	/// <summary>
	/// Selects the spawn anchor of a player and shows the coordinate it seats that player in.
	/// </summary>
	/// <param name="player">The player whose anchor is selected.</param>
	/// <returns>A result stating whether the anchor exists to be selected, and why not when it does not.</returns>
	EditorOperationResult SelectSpawnAnchor(int player);

	/// <summary>
	/// Searches indexed assets across the specified asset types matching terms in the query, ranking by matching term count.
	/// </summary>
	/// <param name="assetTypes">Array of asset categories to filter on, or empty to search all categories.</param>
	/// <param name="query">Space or delimiter separated search string.</param>
	/// <param name="limit">Maximum number of assets to return.</param>
	/// <returns>List of matching assets ordered descending by the number of matching terms.</returns>
	List<Asset> SearchAssets(AssetType[] assetTypes, string query, int limit = 5);

	/// <summary>
	/// Extracts distinct indexed keywords associated with a template in metadata.json to form a reusable search query.
	/// </summary>
	/// <param name="templateSlug">Slug or template ID of the object in metadata.</param>
	/// <returns>A space-separated string of validated search terms indexed in asset storage.</returns>
	string ExtractSearchQuery(string templateSlug);

	/// <summary>
	/// Imports the specified assets into the map workspace if they exist in content addressable storage but are not yet registered in manifest.json.
	/// </summary>
	/// <param name="assets">List of assets to import.</param>
	void ImportAssets(List<Asset> assets);

	/// <summary>
	/// Replaces asset fields on a metadata template with randomly chosen matching assets found via extracted keywords.
	/// </summary>
	/// <param name="templateSlug">Slug or template ID of the object in metadata.</param>
	/// <param name="overwriteExisting">True to overwrite existing non-empty asset fields; false to only populate empty ones.</param>
	void AssignRandomAssetsToTemplate(string templateSlug, bool overwriteExisting = false);

	/// <summary>
	/// Assigns random assets to all templates matching the given template types.
	/// </summary>
	/// <param name="templateTypes">Array of template categories to process.</param>
	/// <param name="overwriteExisting">True to overwrite existing non-empty asset fields; false to only populate empty ones.</param>
	void AssignRandomAssetsToTemplates(TemplateType[] templateTypes, bool overwriteExisting = false);

	/// <summary>
	/// Assigns random assets to all templates across all template categories.
	/// </summary>
	/// <param name="overwriteExisting">True to overwrite existing non-empty asset fields; false to only populate empty ones.</param>
	void AssignRandomAssetsToTemplates(bool overwriteExisting = false);

	/// <summary>
	/// Reads the authoritative terrain grid dimensions and spacing.
	/// </summary>
	/// <returns>The current terrain grid description.</returns>
	TerrainGridInfo GetTerrainGridInfo();

	/// <summary>
	/// Resolves the terrain material swatch indices used when writing generated splat maps.
	/// The returned indices always point at valid swatch slots for the attached map.
	/// </summary>
	/// <returns>The resolved water, ground, rock and cliff material indices.</returns>
	TerrainMaterialPalette GetTerrainMaterialPalette();

	/// <summary>
	/// Reads the cliff texture swatch currently selected in the editor paint controls.
	/// </summary>
	/// <returns>A valid cliff splat map swatch index.</returns>
	int GetSelectedCliffTextureIndex();

	/// <summary>
	/// Discards the entire current map (entities, terrain, selection, history and camera bounds)
	/// and rebuilds a clean blank grid, resetting the workspace file-watch timestamps afterwards.
	/// </summary>
	void ResetMapToBlank();

	/// <summary>
	/// Replaces every terrain cell, splat map entry and pathing code with generated heights and rebuilds
	/// the terrain mesh, water, collision and pathing overlay in one authoritative commit. Water is not
	/// written here: negative tiers become dry basins, so call <see cref="FillWaterPoolAtCell"/> afterwards
	/// to flood each basin through the same cliff-bounded search the editor water tool uses. Adjacent cell
	/// corners are welded to a single height per grid node so the rebuilt surface stays connected.
	/// </summary>
	/// <param name="width">Grid width in cells; must match <see cref="GetTerrainGridInfo"/>.</param>
	/// <param name="depth">Grid depth in cells; must match <see cref="GetTerrainGridInfo"/>.</param>
	/// <param name="tiers">Row-major tier per cell (X fastest). Negative tiers are basins below ground level, zero is flat ground and positive tiers are raised land.</param>
	/// <param name="groundMaterials">Row-major ground material swatch index per cell, matching the tier array layout.</param>
	/// <param name="cliffMaterialIndex">Swatch index written as a solid weight across the cliff splat map.</param>
	/// <returns>True when the layout matched the live grid and was committed; otherwise false.</returns>
	bool ApplyGeneratedTerrain(int width, int depth, ReadOnlySpan<sbyte> tiers, ReadOnlySpan<int> groundMaterials, int cliffMaterialIndex);

	/// <summary>
	/// Replaces the whole terrain with reconstructed data that already carries its own heights, per-node
	/// texture swatches, water bodies and pathing: the shape an image-to-map reconstructor produces, rather
	/// than the coarse tier bands <see cref="ApplyGeneratedTerrain"/> accepts.
	/// </summary>
	/// <remarks>
	/// Every node height is written as authored, so a reconstruction keeps its relief instead of snapping to
	/// whole tiers; the cell's macro tier follows from the corner heights exactly as it does when a height is
	/// painted by hand. Water is written per cell with its own surface, and pathing codes are derived from the
	/// water mode the same way the water tool derives them.
	/// </remarks>
	/// <param name="width">Grid width in cells; must match <see cref="GetTerrainGridInfo"/>.</param>
	/// <param name="depth">Grid depth in cells; must match <see cref="GetTerrainGridInfo"/>.</param>
	/// <param name="nodeHeights">Row-major world-space height per grid node, (width + 1) * (depth + 1) values, X fastest.</param>
	/// <param name="groundMaterials">Row-major ground swatch index per grid node, matching the node height layout.</param>
	/// <param name="cliffMaterials">Row-major cliff swatch index per grid node, matching the node height layout.</param>
	/// <param name="waterModes">Row-major water mode per cell (0 none, 1 shallow, 2 deep), matching the cell layout.</param>
	/// <param name="waterSurfaces">Row-major world-space water surface per cell; ignored where the mode is none.</param>
	/// <param name="waterProfileIndex">Water profile every reconstructed body uses.</param>
	/// <returns>True when the layout matched the live grid and was committed; otherwise false.</returns>
	bool ApplyReconstructedTerrain(int width, int depth, ReadOnlySpan<float> nodeHeights, ReadOnlySpan<int> groundMaterials, ReadOnlySpan<int> cliffMaterials, ReadOnlySpan<byte> waterModes, ReadOnlySpan<float> waterSurfaces, int waterProfileIndex);

	/// <summary>
	/// Replaces the whole terrain with reconstructed data exactly as <see cref="ApplyReconstructedTerrain(int,int,ReadOnlySpan{float},ReadOnlySpan{int},ReadOnlySpan{int},ReadOnlySpan{byte},ReadOnlySpan{float},int)"/>
	/// does, but gives every cell its own water profile, so one map can carry unrelated liquids at once — a sea of
	/// water in one basin and a pool of lava in another — in the single commit the terrain rebuild costs.
	/// </summary>
	/// <param name="width">Grid width in cells; must match <see cref="GetTerrainGridInfo"/>.</param>
	/// <param name="depth">Grid depth in cells; must match <see cref="GetTerrainGridInfo"/>.</param>
	/// <param name="nodeHeights">Row-major world-space height per grid node, (width + 1) * (depth + 1) values, X fastest.</param>
	/// <param name="groundMaterials">Row-major ground swatch index per grid node, matching the node height layout.</param>
	/// <param name="cliffMaterials">Row-major cliff swatch index per grid node, matching the node height layout.</param>
	/// <param name="waterModes">Row-major water mode per cell (0 none, 1 shallow, 2 deep), matching the cell layout.</param>
	/// <param name="waterSurfaces">Row-major world-space water surface per cell; ignored where the mode is none.</param>
	/// <param name="waterProfiles">Row-major water profile index per cell, matching the cell layout; read only where the mode is not none.</param>
	/// <returns>True when the layout matched the live grid and was committed; otherwise false.</returns>
	bool ApplyReconstructedTerrain(int width, int depth, ReadOnlySpan<float> nodeHeights, ReadOnlySpan<int> groundMaterials, ReadOnlySpan<int> cliffMaterials, ReadOnlySpan<byte> waterModes, ReadOnlySpan<float> waterSurfaces, ReadOnlySpan<byte> waterProfiles);

	/// <summary>
	/// Replaces the whole terrain with reconstructed data exactly as <see cref="ApplyReconstructedTerrain(int,int,ReadOnlySpan{float},ReadOnlySpan{int},ReadOnlySpan{int},ReadOnlySpan{byte},ReadOnlySpan{float},ReadOnlySpan{byte})"/>
	/// does, but leaves collision, navigation and the pathing overlay exactly as they were, so a caller can repaint the
	/// map repeatedly while it decides what the final terrain should be.
	/// </summary>
	/// <remarks>
	/// The visual mesh is still rebuilt, because that is the only way the caller sees what it is previewing. Physics
	/// and navigation are rebuilt only by the full apply, and <see cref="ApplyAutomaticPathing"/> is left for the caller
	/// to run once it commits, so a preview costs neither a solids rebuild nor a pathing pass per change.
	/// </remarks>
	/// <param name="width">Grid width in cells; must match <see cref="GetTerrainGridInfo"/>.</param>
	/// <param name="depth">Grid depth in cells; must match <see cref="GetTerrainGridInfo"/>.</param>
	/// <param name="nodeHeights">Row-major world-space height per grid node, (width + 1) * (depth + 1) values, X fastest.</param>
	/// <param name="groundMaterials">Row-major ground swatch index per grid node, matching the node height layout.</param>
	/// <param name="cliffMaterials">Row-major cliff swatch index per grid node, matching the node height layout.</param>
	/// <param name="waterModes">Row-major water mode per cell (0 none, 1 shallow, 2 deep), matching the cell layout.</param>
	/// <param name="waterSurfaces">Row-major world-space water surface per cell; ignored where the mode is none.</param>
	/// <param name="waterProfiles">Row-major water profile index per cell, matching the cell layout; read only where the mode is not none.</param>
	/// <returns>Success, or a refusal when the layout does not match the live grid.</returns>
	EditorOperationResult ApplyReconstructedTerrainPreview(int width, int depth, ReadOnlySpan<float> nodeHeights, ReadOnlySpan<int> groundMaterials, ReadOnlySpan<int> cliffMaterials, ReadOnlySpan<byte> waterModes, ReadOnlySpan<float> waterSurfaces, ReadOnlySpan<byte> waterProfiles);

	/// <summary>
	/// Derives every cell's pathing code from its water state in one pass, so terrain a generator produced carries
	/// the default traversal set: a dry cell allows ground, buildings and flying, while a liquid cell allows shallow
	/// water, deep water and flying. Any pathing painted by hand is overwritten.
	/// </summary>
	/// <returns>Success, or a refusal when the editor has no terrain to derive pathing from.</returns>
	EditorOperationResult ApplyAutomaticPathing();

	/// <summary>
	/// Resets terrain data that the renderer cannot show to canonical default values without changing the visible
	/// terrain. This clears cliff textures hidden under non-cliff ground, ground textures hidden beneath cliff faces,
	/// unused splat slots, water profile and height data on dry cells, and water heights that fall back to the default
	/// water depth.
	/// </summary>
	/// <returns>Success, or a refusal when the editor has no terrain to clean up.</returns>
	EditorOperationResult CleanupTerrainHiddenData();

	/// <summary>
	/// Reports every terrain texture swatch slot of the open workspace, including the ones left empty, so an
	/// image-to-map reconstructor can match an image colour against the textures this map can be painted with.
	/// </summary>
	/// <returns>One entry per swatch slot, in splat index order.</returns>
	TerrainTextureInfo[] GetTerrainTextureInfo();

	/// <summary>
	/// Reports every liquid profile of the open workspace with the colours it is drawn in, so an image-to-map
	/// reconstructor can tell a lava pool from a lake instead of falling back to one profile for every body.
	/// </summary>
	/// <returns>One entry per profile the water tool offers, ordered by profile index.</returns>
	WaterProfileInfo[] GetWaterProfiles();

	/// <summary>
	/// Rebuilds the terrain mesh and collision from the authoritative terrain state.
	/// </summary>
	void RebuildTerrain();

	/// <summary>
	/// Refreshes editor visuals that depend on terrain geometry after a destructive rebuild.
	/// </summary>
	/// <param name="regenerateMinimap">True to regenerate the editor minimap from the new terrain.</param>
	void RefreshEditorAfterTerrainChange(bool regenerateMinimap);

	/// <summary>
	/// Marks the current map document as modified so the editor prompts to save it.
	/// </summary>
	void MarkDocumentModified();

	/// <summary>
	/// Resets the workspace file-watch timestamps so a destructive internal rebuild is not later
	/// reported as an external modification.
	/// </summary>
	void ResetWorkspaceFileWatchTimestamps();

	/// <summary>
	/// Removes every placed unit, prop, decal, effect and drop from the map while leaving the terrain, camera bounds,
	/// coordinates, selection and undo history untouched, so a caller can rebuild the placements of an existing map
	/// without discarding the rest of it.
	/// </summary>
	/// <returns>Success, or a refusal when the editor has no map open.</returns>
	EditorOperationResult ClearPlacedEntities();

	/// <summary>
	/// Spawns a prop or resource node in the editor at a terrain-snapped world position.
	/// </summary>
	/// <param name="propId">Registry id of the prop or resource template.</param>
	/// <param name="x">World X position.</param>
	/// <param name="y">Requested world Y position; the service snaps it to the terrain surface.</param>
	/// <param name="z">World Z position.</param>
	/// <param name="rotationY">Yaw in degrees.</param>
	/// <param name="scale">Uniform scale multiplier.</param>
	/// <returns>True when the prop was spawned; otherwise false.</returns>
	bool PlaceProp(string propId, float x, float y, float z, float rotationY, float scale);

	/// <summary>
	/// Places an item template on the ground as a drop a unit can be sent to collect. The item is saved in
	/// terrain.json and spawned as ground loot when the map is played, so it is the map's item and not a prop.
	/// </summary>
	/// <param name="itemId">Item template id the drop holds.</param>
	/// <param name="x">World X position.</param>
	/// <param name="y">World Y position of the drop.</param>
	/// <param name="z">World Z position.</param>
	/// <returns>True when the drop was placed; otherwise false, which is what an unknown item template reports.</returns>
	bool PlaceItem(string itemId, float x, float y, float z);

	/// <summary>
	/// Resolves prop and resource template ids whose id, display name or model path matches any keyword.
	/// </summary>
	/// <param name="keywords">Case-insensitive keywords to match, for example "tree" or "palm".</param>
	/// <param name="includeResources">True to also search the resource registry (trees and ore nodes live there).</param>
	/// <returns>Matching template ids, or an empty list when nothing matches.</returns>
	List<string> ResolvePropAssetIds(string[] keywords, bool includeResources);

	/// <summary>
	/// Resolves the model file a prop or resource template is drawn with, so an image-to-map reconstructor can read
	/// the colours the asset itself shows instead of guessing them from its template name.
	/// </summary>
	/// <param name="templateId">Registry id of the prop or resource template.</param>
	/// <returns>An absolute path to the model file, or an empty string when the template has no model on disk.</returns>
	string GetPropModelPath(string templateId);

	/// <summary>
	/// Every prop and resource template the open workspace offers, so an image-to-map reconstructor can compare its
	/// colours against every asset a re-import could place instead of against a keyword subset fixed in its own source.
	/// </summary>
	/// <returns>Template ids of every prop and resource, ordered by id.</returns>
	List<string> GetPropAssetIds();

	/// <summary>
	/// Applies the active terrain-brush tool at a world position, including mirror copies and the deferred
	/// mesh, collision and pathing flush.
	/// </summary>
	/// <param name="worldX">World X position of the brush centre.</param>
	/// <param name="worldY">World Y position of the brush centre.</param>
	/// <param name="worldZ">World Z position of the brush centre.</param>
	/// <param name="delta">Frame delta driving continuous brush strength.</param>
	/// <param name="isFirstClick">True on the initial press so the first stroke flushes immediately.</param>
	void ApplyActiveTerrainToolAt(float worldX, float worldY, float worldZ, float delta, bool isFirstClick);

	/// <summary>
	/// Flood-fills ground or cliff textures from a world position using the active mirror mode.
	/// </summary>
	/// <param name="worldX">World X position of the fill origin.</param>
	/// <param name="worldY">World Y position of the fill origin.</param>
	/// <param name="worldZ">World Z position of the fill origin.</param>
	/// <param name="textureIndex">Ground texture swatch index to paint.</param>
	/// <param name="cliff">True to fill the cliff splat map instead of the ground splat map.</param>
	void FloodFillTerrainAt(float worldX, float worldY, float worldZ, int textureIndex, bool cliff);

	/// <summary>
	/// Flood-fills pathing flags from a world position using the active mirror mode.
	/// </summary>
	/// <param name="worldX">World X position of the fill origin.</param>
	/// <param name="worldY">World Y position of the fill origin.</param>
	/// <param name="worldZ">World Z position of the fill origin.</param>
	/// <param name="pathingMask">Bitmask of pathing flags to add or remove.</param>
	/// <param name="addPathing">True to add flags; false to remove them.</param>
	void FloodFillPathingAt(float worldX, float worldY, float worldZ, int pathingMask, bool addPathing);

	/// <summary>
	/// Flood-fills a water pool from a single terrain cell using the same cliff-bounded search as the
	/// editor water tool, and writes a flat water surface at the requested world height. Each filled cell
	/// stores the surface offset for its own tier, so the pool reads as one level body of water and the
	/// water pathing codes and procedural decals match a pool painted by hand.
	/// </summary>
	/// <param name="cellX">Grid X of the seed cell, normally the deepest cell of a basin.</param>
	/// <param name="cellZ">Grid Z of the seed cell.</param>
	/// <param name="waterSurfaceY">World Y of the water surface; the fill stops at terrain that rises above it.</param>
	/// <returns>True when at least one cell was filled; false when the seed is outside the grid, already wet or cannot spread.</returns>
	bool FillWaterPoolAtCell(int cellX, int cellZ, float waterSurfaceY);

	/// <summary>
	/// Flood-fills or clears water from a world position using the active water profile and mirror mode.
	/// </summary>
	/// <param name="worldX">World X position of the fill origin.</param>
	/// <param name="worldY">World Y position of the fill origin.</param>
	/// <param name="worldZ">World Z position of the fill origin.</param>
	/// <param name="removeWater">True to remove water; false to add it.</param>
	void FloodFillWaterAt(float worldX, float worldY, float worldZ, bool removeWater);

	/// <summary>
	/// Copies the current rectangular selection into the editor clipboard.
	/// </summary>
	void CopySelectedArea();

	/// <summary>
	/// Copies the current rectangular selection and erases it from the map.
	/// </summary>
	void CutSelectedArea();

	/// <summary>
	/// Erases terrain, pathing and entities inside the current rectangular selection.
	/// </summary>
	void EraseSelectedArea();

	/// <summary>
	/// Rotates the selected editor object around its Y axis.
	/// </summary>
	/// <param name="degrees">Rotation delta in degrees.</param>
	void RotateSelectedObject(float degrees);

	/// <summary>
	/// Scales the selected editor object by a multiplier.
	/// </summary>
	/// <param name="multiplier">Scale delta to apply.</param>
	void ScaleSelectedObject(float multiplier);

	/// <summary>
	/// Restores the selected editor object to its unscaled size.
	/// </summary>
	void ResetSelectedObjectScale();

	/// <summary>
	/// Deletes the currently selected editor object.
	/// </summary>
	/// <returns>Whether something was deleted, and why not when nothing was.</returns>
	EditorOperationResult DeleteSelectedObject();

	/// <summary>
	/// Discards everything currently in the map and leaves a blank grid of the same size.
	/// </summary>
	/// <returns>Whether the map was cleared, and why not when it was not.</returns>
	EditorOperationResult ClearMap();

	/// <summary>
	/// Resizes the map grid, keeping the terrain and entities that still fit.
	/// The requested size is rounded to the editor's grid multiple and clamped to its supported range,
	/// so the committed size may differ from the requested one; read it back with <see cref="GetTerrainGridInfo"/>.
	/// </summary>
	/// <param name="width">Requested width in cells.</param>
	/// <param name="depth">Requested depth in cells.</param>
	/// <returns>Whether the map was resized, and why not when it was not.</returns>
	EditorOperationResult ResizeMap(int width, int depth);

	/// <summary>Sets how far a model is lifted above the terrain when it is placed.</summary>
	/// <param name="assetKey">Map asset key the model belongs to.</param>
	/// <param name="offset">Vertical offset in world units.</param>
	/// <returns>Whether the change was recorded.</returns>
	EditorOperationResult SetModelYOffset(string assetKey, float offset);

	/// <summary>Sets the uniform size a model is drawn at when it is placed.</summary>
	/// <param name="assetKey">Map asset key the model belongs to.</param>
	/// <param name="scale">Uniform scale multiplier.</param>
	/// <returns>Whether the change was recorded.</returns>
	EditorOperationResult SetModelScale(string assetKey, float scale);

	/// <summary>Sets the collision radius of a model as a fraction of its drawn radius.</summary>
	/// <param name="assetKey">Map asset key the model belongs to.</param>
	/// <param name="ratio">Collision radius divided by drawn radius.</param>
	/// <returns>Whether the change was recorded.</returns>
	EditorOperationResult SetModelCollisionCircleRatio(string assetKey, float ratio);

	/// <summary>Sets the brightness multiplier a model is drawn with.</summary>
	/// <param name="assetKey">Map asset key the model belongs to.</param>
	/// <param name="brightness">Brightness multiplier.</param>
	/// <returns>Whether the change was recorded.</returns>
	EditorOperationResult SetModelBrightness(string assetKey, float brightness);

	/// <summary>Sets the colour tint a model is multiplied by when it is drawn.</summary>
	/// <param name="assetKey">Map asset key the model belongs to.</param>
	/// <param name="red">Red channel, 0 to 1.</param>
	/// <param name="green">Green channel, 0 to 1.</param>
	/// <param name="blue">Blue channel, 0 to 1.</param>
	/// <param name="alpha">Alpha channel, 0 to 1.</param>
	/// <returns>Whether the change was recorded.</returns>
	EditorOperationResult SetModelColorTint(string assetKey, float red, float green, float blue, float alpha);

	/// <summary>Whether a model keeps its own colours instead of being tinted by the owner's player colour.</summary>
	/// <param name="assetKey">Map asset key the model belongs to.</param>
	/// <param name="ignorePlayerColor">True to keep the model's own colours.</param>
	/// <returns>Whether the change was recorded.</returns>
	EditorOperationResult SetModelIgnorePlayerColor(string assetKey, bool ignorePlayerColor);

	/// <summary>Whether a model removes the player colour already painted into its textures.</summary>
	/// <param name="assetKey">Map asset key the model belongs to.</param>
	/// <param name="despillPlayerColor">True to remove the painted player colour.</param>
	/// <returns>Whether the change was recorded.</returns>
	EditorOperationResult SetModelDespillPlayerColor(string assetKey, bool despillPlayerColor);

	/// <summary>Whether a model's colour is normalised so lighting differences between assets do not show.</summary>
	/// <param name="assetKey">Map asset key the model belongs to.</param>
	/// <param name="normalizeLuminance">True to normalise luminance.</param>
	/// <returns>Whether the change was recorded.</returns>
	EditorOperationResult SetModelNormalizeLuminance(string assetKey, bool normalizeLuminance);

	/// <summary>Sets the effect played when a model is created.</summary>
	/// <param name="assetKey">Map asset key the model belongs to.</param>
	/// <param name="shaderKey">Registered shader key, or empty for none.</param>
	/// <returns>Whether the change was recorded.</returns>
	EditorOperationResult SetModelSpawnShader(string assetKey, string shaderKey);

	/// <summary>Sets the effect played when a model is destroyed.</summary>
	/// <param name="assetKey">Map asset key the model belongs to.</param>
	/// <param name="shaderKey">Registered shader key, or empty for none.</param>
	/// <returns>Whether the change was recorded.</returns>
	EditorOperationResult SetModelDeathShader(string assetKey, string shaderKey);

	/// <summary>Whether a model plays a procedural animation instead of a baked one.</summary>
	/// <param name="assetKey">Map asset key the model belongs to.</param>
	/// <param name="enable">True to enable the procedural animation.</param>
	/// <returns>Whether the change was recorded.</returns>
	EditorOperationResult SetModelEnableProceduralAnimation(string assetKey, bool enable);

	/// <summary>Selects which procedural animation a model plays.</summary>
	/// <param name="assetKey">Map asset key the model belongs to.</param>
	/// <param name="animationId">Registered procedural animation id.</param>
	/// <returns>Whether the change was recorded.</returns>
	EditorOperationResult SetModelProceduralAnimation(string assetKey, string animationId);

	/// <summary>Redraws every placed object of an asset so a change to how it looks is visible at once.</summary>
	/// <param name="assetKey">Map asset key to redraw, or empty to redraw every placed object.</param>
	/// <returns>Whether anything was redrawn.</returns>
	EditorOperationResult RefreshPlacedObjectModels(string assetKey = "");

	/// <summary>
	/// Generates a procedural noise texture with the local noise generator, saves it into the open map workspace as a Noise asset, and registers it in manifest.json and metadata.json.
	/// </summary>
	/// <param name="assetName">Asset base name without extension; when empty a unique procedural_noise_N name is chosen.</param>
	/// <param name="resolution">Square texture size in pixels; one of 128, 256, 512 or 1024.</param>
	/// <param name="noiseType">FastNoiseLite noise type: Perlin, Simplex, SimplexSmooth, Cellular, ValueCubic or Value.</param>
	/// <param name="seed">Noise seed.</param>
	/// <param name="frequency">Noise frequency between 0.001 and 0.1.</param>
	/// <param name="fractalType">Fractal type: Fbm, Ridged, PingPong or None.</param>
	/// <param name="octaves">Fractal octave count between 1 and 10.</param>
	/// <param name="lacunarity">Fractal lacunarity between 1.0 and 4.0.</param>
	/// <param name="gain">Fractal gain between 0.05 and 1.0.</param>
	/// <param name="weightedStrength">Fractal weighted strength between 0.0 and 1.0.</param>
	/// <param name="invert">True to invert the generated colors.</param>
	/// <param name="normalize">True to normalize to full contrast.</param>
	/// <param name="flowMap">True to generate a flow map texture.</param>
	/// <param name="colorRamp">True to colorize with a two-color ramp instead of grayscale.</param>
	/// <param name="colorA">Hex color for the low end of the ramp when colorRamp is true.</param>
	/// <param name="colorB">Hex color for the high end of the ramp when colorRamp is true.</param>
	/// <returns>Success, or a refusal explaining why the noise asset could not be generated.</returns>
	EditorOperationResult GenerateNoiseTexture(
		string assetName = "",
		int resolution = 512,
		string noiseType = "Perlin",
		int seed = 1337,
		float frequency = 0.015f,
		string fractalType = "Fbm",
		int octaves = 5,
		float lacunarity = 2.0f,
		float gain = 0.5f,
		float weightedStrength = 0.0f,
		bool invert = false,
		bool normalize = true,
		bool flowMap = false,
		bool colorRamp = false,
		string colorA = "#000000",
		string colorB = "#FFFFFF");

	/// <summary>
	/// Builds reference image prompts from the selected asset options, enhances them with the local Gemma model, and queues local reference image generation with FLUX.2 and BEN3 cutout. For Character assets with Humanoid rig mode, the workflow also runs the reference re-pose pass before 3D generation.
	/// </summary>
	/// <remarks>
	/// Generation runs asynchronously in the workflow queue. Poll <see cref="GetAiAssetGenerationStatus"/> with the returned session id to see the generated reference image paths, then call <see cref="GenerateAiAssetMesh"/> and <see cref="FinalizeAiAssetMesh"/> to build and rig the 3D model.
	/// </remarks>
	/// <param name="subject">Description of the object or character to generate.</param>
	/// <param name="assetKind">Asset kind: Prop, Character, Building, Weapon or Projectile. Sets the reference prompt and mesh face target.</param>
	/// <param name="styleValues">Style option values to include; null uses the editor's saved style selections, and an empty array selects no styles.</param>
	/// <param name="sessionId">Existing workflow session id, or empty to start a new session.</param>
	/// <param name="genderValues">Character gender values to include: Male, Female, both or neither for a random single gender; ignored for non-Character asset kinds.</param>
	/// <param name="teamColorMask">True to include the neon magenta (#FF00FF) team-color accent instruction on Characters and Buildings.</param>
	/// <param name="rigMode">Rig preset for Character assets: None, Humanoid or Generic. Empty uses Humanoid; Generic selects the generic skeleton preset and skips the reference re-pose pass; ignored for other asset kinds. The mode is stored in the session and reused by FinalizeAiAssetMesh when autoRig is true.</param>
	/// <param name="regenerateReferenceAssetBlake3">Existing asset BLAKE3 hash from manifest.json to regenerate as an alternate version; empty generates a normal new asset. The finalized alternate is stored in the local generated asset library without importing it into the open map.</param>
	/// <returns>The launch result with the workflow session id, enhancement job id and built prompts.</returns>
	AiAssetGenerationLaunchResult GenerateAiAssetImages(string subject, string assetKind = "Prop", string[]? styleValues = null, string sessionId = "", string[]? genderValues = null, bool teamColorMask = true, string rigMode = "", string regenerateReferenceAssetBlake3 = "");

	/// <summary>
	/// Queues a local AI asset generation job for a 2D or audio workflow from the shared workflow registry.
	/// </summary>
	/// <remarks>
	/// Supported workflow kinds are decals, tilesheets, icons, sound_effects, music, voice_lines, spell_spritesheets, skyboxes, ribbons and vfx. The 3D mesh workflow uses <see cref="GenerateAiAssetImages"/>, <see cref="GenerateAiAssetMesh"/> and <see cref="FinalizeAiAssetMesh"/>; the animation workflow uses <see cref="GenerateAiAssetAnimation"/>. Generation runs asynchronously in the workflow queue. Poll <see cref="GetAiAssetGenerationStatus"/> with the session id and workflow kind to read generated output paths.
	/// </remarks>
	/// <param name="workflowKind">Workflow kind to run: decals, tilesheets, icons, sound_effects, music, voice_lines, spell_spritesheets, skyboxes, ribbons or vfx.</param>
	/// <param name="subject">Description of the asset to generate.</param>
	/// <param name="variant">Workflow variant; vfx accepts Radial or Vertical and other workflows ignore it.</param>
	/// <param name="sessionId">Existing workflow session id for that workflow kind, or empty to start a new session.</param>
	/// <param name="regenerateReferenceAssetBlake3">Existing asset BLAKE3 hash from manifest.json to regenerate as an alternate version; empty generates a normal new asset. The finalized alternate is stored in the local generated asset library without importing it into the open map.</param>
	/// <returns>The launch result with the workflow session id and queued job id.</returns>
	AiAssetGenerationLaunchResult GenerateAiAsset(string workflowKind, string subject, string variant = "", string sessionId = "", string regenerateReferenceAssetBlake3 = "");

	/// <summary>
	/// Queues a local AI decal generation job (top-down ground decal, 256x256 with background removal).
	/// </summary>
	/// <remarks>
	/// Generation runs asynchronously in the workflow queue. Poll <see cref="GetAiAssetGenerationStatus"/> with the returned session id and workflow kind "decals" to read generated output paths, then call <see cref="FinalizeAiAsset"/> to import the decal into the open map workspace.
	/// </remarks>
	/// <param name="subject">Description of the decal to generate.</param>
	/// <param name="sessionId">Existing decals workflow session id, or empty to start a new session.</param>
	/// <param name="regenerateReferenceAssetBlake3">Existing asset BLAKE3 hash from manifest.json to regenerate as an alternate version; empty generates a normal new asset. The finalized alternate is stored in the local generated asset library without importing it into the open map.</param>
	/// <returns>The launch result with the workflow session id and queued job id.</returns>
	AiAssetGenerationLaunchResult GenerateAiAssetDecals(string subject, string sessionId = "", string regenerateReferenceAssetBlake3 = "");

	/// <summary>
	/// Queues a local AI terrain tilesheet generation job (seamless ground terrain texture, 512x512).
	/// </summary>
	/// <remarks>
	/// Generation runs asynchronously in the workflow queue. Poll <see cref="GetAiAssetGenerationStatus"/> with the returned session id and workflow kind "tilesheets" to read generated output paths, then call <see cref="FinalizeAiAsset"/> to import the texture into the open map workspace.
	/// </remarks>
	/// <param name="subject">Description of the ground texture to generate.</param>
	/// <param name="sessionId">Existing tilesheets workflow session id, or empty to start a new session.</param>
	/// <param name="regenerateReferenceAssetBlake3">Existing asset BLAKE3 hash from manifest.json to regenerate as an alternate version; empty generates a normal new asset. The finalized alternate is stored in the local generated asset library without importing it into the open map.</param>
	/// <returns>The launch result with the workflow session id and queued job id.</returns>
	AiAssetGenerationLaunchResult GenerateAiAssetTilesheets(string subject, string sessionId = "", string regenerateReferenceAssetBlake3 = "");

	/// <summary>
	/// Queues a local AI icon generation job (512x512 with background removal).
	/// </summary>
	/// <remarks>
	/// Generation runs asynchronously in the workflow queue. Poll <see cref="GetAiAssetGenerationStatus"/> with the returned session id and workflow kind "icons" to read generated output paths, then call <see cref="FinalizeAiAsset"/> to import the icon into the open map workspace.
	/// </remarks>
	/// <param name="subject">Description of the icon subject to generate.</param>
	/// <param name="sessionId">Existing icons workflow session id, or empty to start a new session.</param>
	/// <param name="regenerateReferenceAssetBlake3">Existing asset BLAKE3 hash from manifest.json to regenerate as an alternate version; empty generates a normal new asset. The finalized alternate is stored in the local generated asset library without importing it into the open map.</param>
	/// <returns>The launch result with the workflow session id and queued job id.</returns>
	AiAssetGenerationLaunchResult GenerateAiAssetIcons(string subject, string sessionId = "", string regenerateReferenceAssetBlake3 = "");

	/// <summary>
	/// Queues a local AI sound effect generation job (short WAV effect, up to 3 seconds).
	/// </summary>
	/// <remarks>
	/// Generation runs asynchronously in the workflow queue. Poll <see cref="GetAiAssetGenerationStatus"/> with the returned session id and workflow kind "sound_effects" to read generated output paths, then call <see cref="FinalizeAiAsset"/> to convert the WAV to .raud and import it into the open map workspace.
	/// </remarks>
	/// <param name="subject">Description of the sound effect to generate.</param>
	/// <param name="sessionId">Existing sound_effects workflow session id, or empty to start a new session.</param>
	/// <param name="regenerateReferenceAssetBlake3">Existing asset BLAKE3 hash from manifest.json to regenerate as an alternate version; empty generates a normal new asset. The finalized alternate is stored in the local generated asset library without importing it into the open map.</param>
	/// <returns>The launch result with the workflow session id and queued job id.</returns>
	AiAssetGenerationLaunchResult GenerateAiAssetSoundEffects(string subject, string sessionId = "", string regenerateReferenceAssetBlake3 = "");

	/// <summary>
	/// Queues a local AI music generation job (WAV track, up to 60 seconds).
	/// </summary>
	/// <remarks>
	/// Generation runs asynchronously in the workflow queue. Poll <see cref="GetAiAssetGenerationStatus"/> with the returned session id and workflow kind "music" to read generated output paths, then call <see cref="FinalizeAiAsset"/> to convert the WAV to .raud and import it into the open map workspace.
	/// </remarks>
	/// <param name="subject">Description of the music track to generate.</param>
	/// <param name="sessionId">Existing music workflow session id, or empty to start a new session.</param>
	/// <param name="regenerateReferenceAssetBlake3">Existing asset BLAKE3 hash from manifest.json to regenerate as an alternate version; empty generates a normal new asset. The finalized alternate is stored in the local generated asset library without importing it into the open map.</param>
	/// <returns>The launch result with the workflow session id and queued job id.</returns>
	AiAssetGenerationLaunchResult GenerateAiAssetMusic(string subject, string sessionId = "", string regenerateReferenceAssetBlake3 = "");

	/// <summary>
	/// Queues a local AI voice line generation job, which asks Gemma for a voice design and three spoken lines and synthesizes one WAV per line.
	/// </summary>
	/// <remarks>
	/// Generation runs asynchronously in the workflow queue. Poll <see cref="GetAiAssetGenerationStatus"/> with the returned session id and workflow kind "voice_lines" to read generated output paths, then call <see cref="FinalizeAiAsset"/> to convert a selected WAV to .raud and import it into the open map workspace.
	/// </remarks>
	/// <param name="subject">Description of the speaking character or voice line subject.</param>
	/// <param name="sessionId">Existing voice_lines workflow session id, or empty to start a new session.</param>
	/// <param name="regenerateReferenceAssetBlake3">Existing asset BLAKE3 hash from manifest.json to regenerate as an alternate version; empty generates a normal new asset. The finalized alternate is stored in the local generated asset library without importing it into the open map.</param>
	/// <returns>The launch result with the workflow session id and queued job id.</returns>
	AiAssetGenerationLaunchResult GenerateAiAssetVoiceLines(string subject, string sessionId = "", string regenerateReferenceAssetBlake3 = "");

	/// <summary>
	/// Queues a local AI spell spritesheet generation job (4x4 grid of 16 animation frames, 2048x2048).
	/// </summary>
	/// <remarks>
	/// Generation runs asynchronously in the workflow queue. Poll <see cref="GetAiAssetGenerationStatus"/> with the returned session id and workflow kind "spell_spritesheets" to read generated output paths, then call <see cref="FinalizeAiAsset"/> to import the spritesheet into the open map workspace.
	/// </remarks>
	/// <param name="subject">Description of the spell effect to generate.</param>
	/// <param name="sessionId">Existing spell_spritesheets workflow session id, or empty to start a new session.</param>
	/// <param name="regenerateReferenceAssetBlake3">Existing asset BLAKE3 hash from manifest.json to regenerate as an alternate version; empty generates a normal new asset. The finalized alternate is stored in the local generated asset library without importing it into the open map.</param>
	/// <returns>The launch result with the workflow session id and queued job id.</returns>
	AiAssetGenerationLaunchResult GenerateAiAssetSpellSpritesheets(string subject, string sessionId = "", string regenerateReferenceAssetBlake3 = "");

	/// <summary>
	/// Queues a local AI skybox generation job (equirectangular 360-degree panorama, 2048x1024).
	/// </summary>
	/// <remarks>
	/// Generation runs asynchronously in the workflow queue. Poll <see cref="GetAiAssetGenerationStatus"/> with the returned session id and workflow kind "skyboxes" to read generated output paths, then call <see cref="FinalizeAiAsset"/> to import the skybox into the open map workspace.
	/// </remarks>
	/// <param name="subject">Description of the skybox theme.</param>
	/// <param name="sessionId">Existing skyboxes workflow session id, or empty to start a new session.</param>
	/// <param name="regenerateReferenceAssetBlake3">Existing asset BLAKE3 hash from manifest.json to regenerate as an alternate version; empty generates a normal new asset. The finalized alternate is stored in the local generated asset library without importing it into the open map.</param>
	/// <returns>The launch result with the workflow session id and queued job id.</returns>
	AiAssetGenerationLaunchResult GenerateAiAssetSkyboxes(string subject, string sessionId = "", string regenerateReferenceAssetBlake3 = "");

	/// <summary>
	/// Queues a local AI ribbon texture generation job (horizontal particle ribbon trail, 512x512 with background removal).
	/// </summary>
	/// <remarks>
	/// Generation runs asynchronously in the workflow queue. Poll <see cref="GetAiAssetGenerationStatus"/> with the returned session id and workflow kind "ribbons" to read generated output paths, then call <see cref="FinalizeAiAsset"/> to import the ribbon texture into the open map workspace.
	/// </remarks>
	/// <param name="subject">Description of the ribbon trail to generate.</param>
	/// <param name="sessionId">Existing ribbons workflow session id, or empty to start a new session.</param>
	/// <param name="regenerateReferenceAssetBlake3">Existing asset BLAKE3 hash from manifest.json to regenerate as an alternate version; empty generates a normal new asset. The finalized alternate is stored in the local generated asset library without importing it into the open map.</param>
	/// <returns>The launch result with the workflow session id and queued job id.</returns>
	AiAssetGenerationLaunchResult GenerateAiAssetRibbons(string subject, string sessionId = "", string regenerateReferenceAssetBlake3 = "");

	/// <summary>
	/// Queues a local AI VFX texture generation job with the requested orientation variant (512x512).
	/// </summary>
	/// <remarks>
	/// Generation runs asynchronously in the workflow queue. Poll <see cref="GetAiAssetGenerationStatus"/> with the returned session id and workflow kind "vfx" to read generated output paths, then call <see cref="FinalizeAiAsset"/> to import the VFX texture into the open map workspace. Use <see cref="GenerateAiAssetVfxRadial"/> or <see cref="GenerateAiAssetVfxVertical"/> when the orientation is known.
	/// </remarks>
	/// <param name="subject">Description of the visual effect to generate.</param>
	/// <param name="variant">Orientation variant: Radial (top-down radial mask) or Vertical (upward rising stream). Defaults to Radial.</param>
	/// <param name="sessionId">Existing vfx workflow session id, or empty to start a new session.</param>
	/// <param name="regenerateReferenceAssetBlake3">Existing asset BLAKE3 hash from manifest.json to regenerate as an alternate version; empty generates a normal new asset. The finalized alternate is stored in the local generated asset library without importing it into the open map.</param>
	/// <returns>The launch result with the workflow session id and queued job id.</returns>
	AiAssetGenerationLaunchResult GenerateAiAssetVfx(string subject, string variant = "Radial", string sessionId = "", string regenerateReferenceAssetBlake3 = "");

	/// <summary>
	/// Queues a local AI radial VFX texture generation job (top-down radial mask, 512x512).
	/// </summary>
	/// <remarks>
	/// Generation runs asynchronously in the workflow queue. Poll <see cref="GetAiAssetGenerationStatus"/> with the returned session id and workflow kind "vfx" to read generated output paths, then call <see cref="FinalizeAiAsset"/> to import the VFX texture into the open map workspace.
	/// </remarks>
	/// <param name="subject">Description of the visual effect to generate.</param>
	/// <param name="sessionId">Existing vfx workflow session id, or empty to start a new session.</param>
	/// <param name="regenerateReferenceAssetBlake3">Existing asset BLAKE3 hash from manifest.json to regenerate as an alternate version; empty generates a normal new asset. The finalized alternate is stored in the local generated asset library without importing it into the open map.</param>
	/// <returns>The launch result with the workflow session id and queued job id.</returns>
	AiAssetGenerationLaunchResult GenerateAiAssetVfxRadial(string subject, string sessionId = "", string regenerateReferenceAssetBlake3 = "");

	/// <summary>
	/// Queues a local AI vertical VFX texture generation job (upward rising stream, 512x512).
	/// </summary>
	/// <remarks>
	/// Generation runs asynchronously in the workflow queue. Poll <see cref="GetAiAssetGenerationStatus"/> with the returned session id and workflow kind "vfx" to read generated output paths, then call <see cref="FinalizeAiAsset"/> to import the VFX texture into the open map workspace.
	/// </remarks>
	/// <param name="subject">Description of the visual effect to generate.</param>
	/// <param name="sessionId">Existing vfx workflow session id, or empty to start a new session.</param>
	/// <param name="regenerateReferenceAssetBlake3">Existing asset BLAKE3 hash from manifest.json to regenerate as an alternate version; empty generates a normal new asset. The finalized alternate is stored in the local generated asset library without importing it into the open map.</param>
	/// <returns>The launch result with the workflow session id and queued job id.</returns>
	AiAssetGenerationLaunchResult GenerateAiAssetVfxVertical(string subject, string sessionId = "", string regenerateReferenceAssetBlake3 = "");

	/// <summary>
	/// Queues a local AI skeletal animation generation job that enhances the motion prompt, animates the referenced rigged mesh with Chimera, and imports the resulting .ranim clip into the open map workspace.
	/// </summary>
	/// <remarks>
	/// Generation runs asynchronously in the workflow queue. The workflow enhances the prompt with local Gemma, generates a skeletal animation clip with Chimera against the reference mesh skeleton, and finalizes the clip as &lt;assetName&gt;.ranim under Assets/animations with manifest category Animation. Poll <see cref="GetAiAssetGenerationStatus"/> with the returned session id and workflow kind "animation" and read the imported .ranim path from FinalizedAssets, or the raw .glb from GeneratedOutputs. Meshes without an embedded skeleton are auto-rigged by Chimera before animation. The Chimera motion quality gate fails the job without importing a clip when the rig cannot follow the generated motion.
	/// </remarks>
	/// <param name="subject">Description of the motion clip to generate, for example "heavy roar with head raised".</param>
	/// <param name="referenceMeshPath">Path to the reference rigged .rmesh, absolute or relative to the open map workspace; use FinalizedModels[].OutputPath from a rigged 3D session or an existing .rmesh asset.</param>
	/// <param name="assetName">Output clip and file base name; empty derives one from the subject.</param>
	/// <param name="sessionId">Existing animation workflow session id to add another clip to, or empty to start a new animation session.</param>
	/// <param name="regenerateReferenceAssetBlake3">Existing asset BLAKE3 hash from manifest.json to regenerate as an alternate version; empty generates a normal new asset. The finalized alternate is stored in the local generated asset library without importing it into the open map.</param>
	/// <returns>The launch result with the workflow session id and queued job id.</returns>
	AiAssetGenerationLaunchResult GenerateAiAssetAnimation(string subject, string referenceMeshPath, string assetName = "", string sessionId = "", string regenerateReferenceAssetBlake3 = "");

	/// <summary>
	/// Finalizes a generated non-3D workflow output into its canonical Realm asset format (.rtex, .raud or .ranim) and imports it into the open map workspace with metadata and a manifest entry.
	/// </summary>
	/// <remarks>
	/// Finalization runs asynchronously in the workflow queue. Poll <see cref="GetAiAssetGenerationStatus"/> for the imported path under FinalizedAssets. Animation workflows finalize automatically to .ranim when queued; calling this method with an animation session id re-finalizes the selected generated animation version under a new asset name.
	/// </remarks>
	/// <param name="versionId">Generated output version id; empty selects the latest generated output in the session (for animation, the latest animation motion clip).</param>
	/// <param name="assetName">File and template base name for the imported asset; empty derives one from the version id.</param>
	/// <param name="sessionId">Existing workflow session id for a non-3D workflow, including animation.</param>
	/// <returns>Success when finalization was queued, or a refusal explaining why not.</returns>
	EditorOperationResult FinalizeAiAsset(string versionId = "", string assetName = "", string sessionId = "");

	/// <summary>
	/// Queues the local 3D pipeline (TRELLIS.2 Turbo mesh and GameAsset-Tex 4B texturing) for a generated reference image.
	/// </summary>
	/// <param name="referenceVersionId">Reference image version id; empty selects the latest reference image in the session.</param>
	/// <param name="sessionId">Existing workflow session id, or empty to use the latest session.</param>
	/// <returns>Success when the pipeline was queued, or a refusal explaining why not.</returns>
	EditorOperationResult GenerateAiAssetMesh(string referenceVersionId = "", string sessionId = "");

	/// <summary>
	/// Finalizes a generated textured GLB model into a .rmesh asset, auto-rigs Characters with the selected rig preset, masks player color for Characters and Buildings, then imports the result into the open map workspace with metadata, tags and a manifest entry.
	/// </summary>
	/// <remarks>
	/// The session GLB stays in the workflow session as the editable intermediate. Finalization runs asynchronously in the workflow queue; poll <see cref="GetAiAssetGenerationStatus"/> for the imported .rmesh path under FinalizedModels. For generic rigs, pass rigMode "Generic" or set it when calling <see cref="GenerateAiAssetImages"/>.
	/// </remarks>
	/// <param name="texturedVersionId">Textured model version id; empty selects the latest textured model in the session.</param>
	/// <param name="assetName">File and template base name for the imported asset; empty derives one from the version id.</param>
	/// <param name="assetKind">Asset kind: Prop, Character, Building, Weapon or Projectile; overrides the asset kind stored on the source reference image when set, and inherits it when empty.</param>
	/// <param name="maskColor">Player color chroma key, defaulting to the magenta accent key.</param>
	/// <param name="autoRig">True to auto-rig Characters with the session's rig mode before player color masking; false disables rigging. Ignored when rigMode is not empty or for non-Character asset kinds.</param>
	/// <param name="applyPlayerColor">True to mask player color on Characters and Buildings; ignored for Props.</param>
	/// <param name="sessionId">Existing workflow session id, or empty to use the latest session.</param>
	/// <param name="rigMode">Rig preset for Character assets: None, Humanoid or Generic. When provided, overrides autoRig; Generic uses the generic skeleton preset. When empty and autoRig is true, the rig mode stored by GenerateAiAssetImages is used. Ignored for other asset kinds.</param>
	/// <returns>Success when finalization was queued, or a refusal explaining why not.</returns>
	EditorOperationResult FinalizeAiAssetMesh(
		string texturedVersionId = "",
		string assetName = "",
		string assetKind = "",
		string maskColor = "#FF00FF",
		bool autoRig = true,
		bool applyPlayerColor = true,
		string sessionId = "",
		string rigMode = "");

	/// <summary>
	/// Reads the current state, jobs and generated file paths of a local AI asset generation session.
	/// </summary>
	/// <param name="sessionId">Workflow session id, or empty to read the latest session.</param>
	/// <param name="workflowKind">Workflow kind to read when sessionId is empty, for example reference_3d or animation; empty reads the latest 3D mesh workflow session.</param>
	/// <returns>The current session status, including job states and generated output paths. FinalizedModels holds the imported .rmesh assets for 3D sessions with their RigMode (None, Humanoid or Generic); FinalizedAssets holds imported .rmesh, .rtex, .raud or .ranim paths for any workflow.</returns>
	AiAssetGenerationStatus GetAiAssetGenerationStatus(string sessionId = "", string workflowKind = "");
}
