using System.Runtime.InteropServices;
namespace Realm.Ecs.Components.Core
{
	/// <summary>
	/// Represents the active upgrades purchased by a player entity.
	/// </summary>
	[StructLayout(LayoutKind.Sequential, Pack = 4)]
	public struct PlayerUpgrades
	{
		/// <summary>Whether the weapons upgrade is bought, stored as a byte so the component stays blittable.</summary>
		public byte WeaponsUpgradeByte;

		/// <summary>Whether the player's weapons upgrade is bought, which raises the damage of the units it trains.</summary>
		public bool WeaponsUpgrade
		{
			get => WeaponsUpgradeByte != 0;
			set => WeaponsUpgradeByte = value ? (byte)1 : (byte)0;
		}

		/// <summary>Whether the shields upgrade is bought, stored as a byte so the component stays blittable.</summary>
		public byte ShieldsUpgradeByte;

		/// <summary>Whether the player's shields upgrade is bought, which raises the armor of the units it trains.</summary>
		public bool ShieldsUpgrade
		{
			get => ShieldsUpgradeByte != 0;
			set => ShieldsUpgradeByte = value ? (byte)1 : (byte)0;
		}

		/// <summary>Whether the harvesting upgrade is bought, stored as a byte so the component stays blittable.</summary>
		public byte HarvestingUpgradeByte;

		/// <summary>Whether the player's harvesting upgrade is bought, which raises how much each gather trip brings back.</summary>
		public bool HarvestingUpgrade
		{
			get => HarvestingUpgradeByte != 0;
			set => HarvestingUpgradeByte = value ? (byte)1 : (byte)0;
		}

		/// <summary>States the upgrades a player starts a match with.</summary>
		/// <param name="weaponsUpgrade">Whether the weapons upgrade starts bought.</param>
		/// <param name="shieldsUpgrade">Whether the shields upgrade starts bought.</param>
		/// <param name="harvestingUpgrade">Whether the harvesting upgrade starts bought.</param>
		public PlayerUpgrades(bool weaponsUpgrade, bool shieldsUpgrade, bool harvestingUpgrade)
		{
			WeaponsUpgradeByte = weaponsUpgrade ? (byte)1 : (byte)0;
			ShieldsUpgradeByte = shieldsUpgrade ? (byte)1 : (byte)0;
			HarvestingUpgradeByte = harvestingUpgrade ? (byte)1 : (byte)0;
		}
	}
}