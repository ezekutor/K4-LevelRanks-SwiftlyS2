using Dommel;

namespace K4Ranks;

internal static class DatabaseTableNames
{
	private static string _prefix = "lvl";

	public static string Base => $"{_prefix}_base";
	public static string Settings => $"{Base}_settings";
	public static string Weapons => $"{Base}_weapons";
	public static string Hits => $"{Base}_hits";
	public static string MigrationVersion => $"{Base}_version";

	public static void Configure(string? prefix)
	{
		_prefix = string.IsNullOrWhiteSpace(prefix) ? "lvl" : prefix.Trim();
	}
}

internal sealed class DynamicTableNameResolver : ITableNameResolver
{
	public string ResolveTableName(Type type)
	{
		if (type == typeof(PlayerData))
			return DatabaseTableNames.Base;

		if (type == typeof(PlayerSettings))
			return DatabaseTableNames.Settings;

		if (type == typeof(WeaponStatRecord))
			return DatabaseTableNames.Weapons;

		if (type == typeof(HitData))
			return DatabaseTableNames.Hits;

		return type.Name;
	}
}
