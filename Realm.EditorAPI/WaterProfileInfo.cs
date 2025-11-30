namespace Realm.EditorAPI;

/// <summary>
/// Describes one liquid profile the open workspace can paint water with, so an image-to-map
/// reconstructor can compare an image colour against the liquids this map actually owns.
/// </summary>
/// <param name="ProfileIndex">Index the water tool writes into a terrain cell's water profile slot.</param>
/// <param name="Name">Name the profile shows in the editor, which is what the author recognises.</param>
/// <param name="ShallowColorHex">Shader colour of shallow water in the profile, as an #RRGGBBAA hex string.</param>
/// <param name="DeepColorHex">Shader colour of deep water in the profile, as an #RRGGBBAA hex string.</param>
public readonly record struct WaterProfileInfo(byte ProfileIndex, string Name, string ShallowColorHex, string DeepColorHex);
