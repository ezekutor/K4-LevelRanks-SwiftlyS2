using Dommel;

namespace K4Ranks;

internal static class DatabaseTableNames
{
	private static string _prefix = "base";

	public static string Base => $"lvl_{_prefix}";
	public static string Settings => $"{Base}_settings";
	public static string Weapons => $"{Base}_weapons";
	public static string Hits => $"{Base}_hits";
	public static string MigrationVersion => $"{Base}_version";

	public static void Configure(string? prefix)
	{
		var normalized = string.IsNullOrWhiteSpace(prefix) ? "base" : prefix.Trim();

		if (normalized.StartsWith("lvl_", StringComparison.OrdinalIgnoreCase))
			normalized = normalized[4..];

		_prefix = normalized;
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
