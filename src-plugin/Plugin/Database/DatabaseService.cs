using Dommel;
using K4Ranks.Database.Migrations;
using Microsoft.Extensions.Logging;

namespace K4Ranks;

public sealed partial class Plugin
{
	/// <summary>
	/// Database service - LVL Ranks compatible structure
	/// </summary>
	public sealed partial class DatabaseService
	{
		/* ==================== Fields ==================== */

		private readonly string _connectionName;
		private readonly string _tablePrefix;
		private readonly int _purgeDays;
		private readonly int _startPoints;
		private readonly ModuleConfig _modules;

		/* ==================== Properties ==================== */

		public bool IsEnabled { get; private set; }

		/* ==================== Constructor ==================== */

		public DatabaseService(string connectionName, string tablePrefix, int purgeDays, int startPoints, ModuleConfig modules)
		{
			_connectionName = connectionName;
			_tablePrefix = tablePrefix;
			_purgeDays = purgeDays;
			_startPoints = startPoints;
			_modules = modules;
		}

		/* ==================== Initialization ==================== */

		public async Task InitializeAsync()
		{
			try
			{
				DatabaseTableNames.Configure(_tablePrefix);
				DommelMapper.SetTableNameResolver(new DynamicTableNameResolver());

				using var connection = Core.Database.GetConnection(_connectionName);

				try
				{
					// Run FluentMigrator migrations
					MigrationRunner.RunMigrations(connection, _tablePrefix);
				}
				catch (Exception ex) when (IsMigratorAssemblyLoadFailure(ex))
				{
					Core.Logger.LogWarning(ex,
						"FluentMigrator provider assembly is missing. Skipping migrations and continuing with existing schema.");
				}

				IsEnabled = true;

				LogInitializedTables();
			}
			catch (Exception ex)
			{
				Core.Logger.LogError(ex, "Failed to initialize database");
				IsEnabled = false;
			}
		}

		private static bool IsMigratorAssemblyLoadFailure(Exception ex)
		{
			if (ex is FileNotFoundException or FileLoadException or TypeLoadException)
				return true;

			if (ex.InnerException != null)
				return IsMigratorAssemblyLoadFailure(ex.InnerException);

			return false;
		}

		private void LogInitializedTables()
		{
			var tables = new List<string> { DatabaseTableNames.Base, DatabaseTableNames.Settings };

			if (_modules.WeaponStatsEnabled)
				tables.Add(DatabaseTableNames.Weapons);

			if (_modules.HitStatsEnabled)
				tables.Add(DatabaseTableNames.Hits);

			Core.Logger.LogInformation("Database initialized with migrations. Tables: {Tables}", string.Join(", ", tables));
		}

		/* ==================== Maintenance ==================== */

		public async Task PurgeOldDataAsync()
		{
			if (!IsEnabled || _purgeDays <= 0)
				return;

			try
			{
				var cutoffTimestamp = (int)DateTimeOffset.UtcNow.AddDays(-_purgeDays).ToUnixTimeSeconds();

				using var connection = Core.Database.GetConnection(_connectionName);
				connection.Open();

				// Dommel doesn't support complex WHERE with AND, use Dapper for this
				var deleted = await connection.DeleteMultipleAsync<PlayerData>(
					p => p.LastConnect < cutoffTimestamp && p.LastConnect > 0);

				if (deleted > 0)
					Core.Logger.LogInformation("Purged {Count} inactive players (>{Days} days)", deleted, _purgeDays);
			}
			catch (Exception ex)
			{
				Core.Logger.LogError(ex, "Failed to purge old records");
			}
		}

		public async Task ResetPlayerAsync(string visibleSteamId)
		{
			if (!IsEnabled)
				return;

			try
			{
				await ResetPlayerStatsAsync(visibleSteamId);
				await ResetPlayerModuleDataAsync(visibleSteamId);
			}
			catch (Exception ex)
			{
				Core.Logger.LogError(ex, "Failed to reset player {Steam}", visibleSteamId);
			}
		}

		private async Task ResetPlayerStatsAsync(string visibleSteamId)
		{
			using var connection = Core.Database.GetConnection(_connectionName);
			connection.Open();

			var player = await connection.GetAsync<PlayerData>(visibleSteamId);
			if (player == null)
				return;

			// Reset all stats
			player.Value = _startPoints;
			player.Rank = 0;
			player.Kills = 0;
			player.Deaths = 0;
			player.Shoots = 0;
			player.Hits = 0;
			player.Headshots = 0;
			player.Assists = 0;
			player.RoundWin = 0;
			player.RoundLose = 0;
			player.Playtime = 0;
			player.GameWins = 0;
			player.GameLosses = 0;
			player.GamesPlayed = 0;
			player.RoundsPlayed = 0;
			player.Damage = 0;

			await connection.UpdateAsync(player);
		}

		private async Task ResetPlayerModuleDataAsync(string visibleSteamId)
		{
			using var connection = Core.Database.GetConnection(_connectionName);
			connection.Open();

			if (_modules.WeaponStatsEnabled)
			{
				await connection.DeleteMultipleAsync<WeaponStatRecord>(w => w.Steam == visibleSteamId);
			}

			if (_modules.HitStatsEnabled)
			{
				var hitData = await connection.GetAsync<HitData>(visibleSteamId);
				if (hitData != null)
				{
					await connection.DeleteAsync(hitData);
				}
			}
		}
	}
}
