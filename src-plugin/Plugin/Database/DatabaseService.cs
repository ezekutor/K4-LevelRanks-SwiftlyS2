using Dapper;
using Dommel;
using K4Ranks.Database.Migrations;
using Microsoft.Extensions.Logging;
using Microsoft.Data.Sqlite;
using MySqlConnector;
using Npgsql;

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
						"FluentMigrator provider assembly is missing. Falling back to built-in schema creation.");
				}

				// Safety net: ensure required tables exist even if migrations were skipped or partially applied.
				EnsureSchemaWithoutMigrator(connection);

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

		private void EnsureSchemaWithoutMigrator(System.Data.IDbConnection connection)
		{
			connection.Open();

			if (connection is MySqlConnection || connection.GetType().Name.Contains("MySql", StringComparison.OrdinalIgnoreCase))
			{
				EnsureMySqlSchema(connection);
				return;
			}

			if (connection is NpgsqlConnection || connection.GetType().Name.Contains("Npgsql", StringComparison.OrdinalIgnoreCase))
			{
				EnsurePostgresSchema(connection);
				return;
			}

			if (connection is SqliteConnection || connection.GetType().Name.Contains("Sqlite", StringComparison.OrdinalIgnoreCase) || connection.GetType().Name.Contains("SQLite", StringComparison.OrdinalIgnoreCase))
			{
				EnsureSqliteSchema(connection);
				return;
			}

			throw new NotSupportedException($"Unsupported database type for fallback schema creation: {connection.GetType().Name}");
		}

		private void EnsureMySqlSchema(System.Data.IDbConnection connection)
		{
			connection.Execute($"""
				CREATE TABLE IF NOT EXISTS `{DatabaseTableNames.Base}` (
					`steam` VARCHAR(32) NOT NULL,
					`name` VARCHAR(64) NOT NULL DEFAULT '',
					`value` INT NOT NULL DEFAULT 0,
					`rank` INT NOT NULL DEFAULT 0,
					`kills` INT NOT NULL DEFAULT 0,
					`deaths` INT NOT NULL DEFAULT 0,
					`shoots` BIGINT NOT NULL DEFAULT 0,
					`hits` BIGINT NOT NULL DEFAULT 0,
					`headshots` INT NOT NULL DEFAULT 0,
					`assists` INT NOT NULL DEFAULT 0,
					`round_win` INT NOT NULL DEFAULT 0,
					`round_lose` INT NOT NULL DEFAULT 0,
					`playtime` BIGINT NOT NULL DEFAULT 0,
					`lastconnect` INT NOT NULL DEFAULT 0,
					`game_wins` INT NOT NULL DEFAULT 0,
					`game_losses` INT NOT NULL DEFAULT 0,
					`games_played` INT NOT NULL DEFAULT 0,
					`rounds_played` INT NOT NULL DEFAULT 0,
					`damage` BIGINT NOT NULL DEFAULT 0,
					PRIMARY KEY (`steam`)
				);
			""");

			EnsureMySqlIndex(connection, DatabaseTableNames.Base, $"idx_{DatabaseTableNames.Base}_value", "`value` DESC");
			EnsureMySqlIndex(connection, DatabaseTableNames.Base, $"idx_{DatabaseTableNames.Base}_visiblerank", "`rank`");
			EnsureMySqlIndex(connection, DatabaseTableNames.Base, $"idx_{DatabaseTableNames.Base}_lastconnect", "`lastconnect`");

			connection.Execute($"""
				CREATE TABLE IF NOT EXISTS `{DatabaseTableNames.Settings}` (
					`steam` VARCHAR(32) NOT NULL,
					`messages` TINYINT(1) NOT NULL DEFAULT 1,
					`summary` TINYINT(1) NOT NULL DEFAULT 0,
					`rankchanges` TINYINT(1) NOT NULL DEFAULT 1,
					PRIMARY KEY (`steam`)
				);
			""");

			if (_modules.WeaponStatsEnabled)
			{
				connection.Execute($"""
					CREATE TABLE IF NOT EXISTS `{DatabaseTableNames.Weapons}` (
						`steam` VARCHAR(32) NOT NULL,
						`classname` VARCHAR(64) NOT NULL,
						`kills` INT NOT NULL DEFAULT 0,
						`deaths` INT NOT NULL DEFAULT 0,
						`headshots` INT NOT NULL DEFAULT 0,
						`hits` BIGINT NOT NULL DEFAULT 0,
						`shots` BIGINT NOT NULL DEFAULT 0,
						`damage` BIGINT NOT NULL DEFAULT 0,
						PRIMARY KEY (`steam`, `classname`)
					);
				""");
				EnsureMySqlIndex(connection, DatabaseTableNames.Weapons, $"idx_{DatabaseTableNames.Weapons}_steam", "`steam`");
			}

			if (_modules.HitStatsEnabled)
			{
				connection.Execute($"""
					CREATE TABLE IF NOT EXISTS `{DatabaseTableNames.Hits}` (
						`SteamID` VARCHAR(32) NOT NULL,
						`DmgHealth` BIGINT NOT NULL DEFAULT 0,
						`DmgArmor` BIGINT NOT NULL DEFAULT 0,
						`Head` INT NOT NULL DEFAULT 0,
						`Chest` INT NOT NULL DEFAULT 0,
						`Belly` INT NOT NULL DEFAULT 0,
						`LeftArm` INT NOT NULL DEFAULT 0,
						`RightArm` INT NOT NULL DEFAULT 0,
						`LeftLeg` INT NOT NULL DEFAULT 0,
						`RightLeg` INT NOT NULL DEFAULT 0,
						`Neak` INT NOT NULL DEFAULT 0,
						PRIMARY KEY (`SteamID`)
					);
				""");
			}
		}

		private static void EnsureMySqlIndex(System.Data.IDbConnection connection, string table, string indexName, string columnsSql)
		{
			const string existsSql = """
				SELECT COUNT(*)
				FROM information_schema.statistics
				WHERE table_schema = DATABASE()
				  AND table_name = @TableName
				  AND index_name = @IndexName;
			""";

			var exists = connection.ExecuteScalar<int>(existsSql, new { TableName = table, IndexName = indexName });
			if (exists == 0)
				connection.Execute($"CREATE INDEX `{indexName}` ON `{table}` ({columnsSql});");
		}

		private void EnsurePostgresSchema(System.Data.IDbConnection connection)
		{
			connection.Execute($"""
				CREATE TABLE IF NOT EXISTS \"{DatabaseTableNames.Base}\" (
					\"steam\" VARCHAR(32) PRIMARY KEY,
					\"name\" VARCHAR(64) NOT NULL DEFAULT '',
					\"value\" INTEGER NOT NULL DEFAULT 0,
					\"rank\" INTEGER NOT NULL DEFAULT 0,
					\"kills\" INTEGER NOT NULL DEFAULT 0,
					\"deaths\" INTEGER NOT NULL DEFAULT 0,
					\"shoots\" BIGINT NOT NULL DEFAULT 0,
					\"hits\" BIGINT NOT NULL DEFAULT 0,
					\"headshots\" INTEGER NOT NULL DEFAULT 0,
					\"assists\" INTEGER NOT NULL DEFAULT 0,
					\"round_win\" INTEGER NOT NULL DEFAULT 0,
					\"round_lose\" INTEGER NOT NULL DEFAULT 0,
					\"playtime\" BIGINT NOT NULL DEFAULT 0,
					\"lastconnect\" INTEGER NOT NULL DEFAULT 0,
					\"game_wins\" INTEGER NOT NULL DEFAULT 0,
					\"game_losses\" INTEGER NOT NULL DEFAULT 0,
					\"games_played\" INTEGER NOT NULL DEFAULT 0,
					\"rounds_played\" INTEGER NOT NULL DEFAULT 0,
					\"damage\" BIGINT NOT NULL DEFAULT 0
				);
			""");
			connection.Execute($"CREATE INDEX IF NOT EXISTS \"idx_{DatabaseTableNames.Base}_value\" ON \"{DatabaseTableNames.Base}\" (\"value\" DESC);");
			connection.Execute($"CREATE INDEX IF NOT EXISTS \"idx_{DatabaseTableNames.Base}_visiblerank\" ON \"{DatabaseTableNames.Base}\" (\"rank\");");
			connection.Execute($"CREATE INDEX IF NOT EXISTS \"idx_{DatabaseTableNames.Base}_lastconnect\" ON \"{DatabaseTableNames.Base}\" (\"lastconnect\");");
			connection.Execute($"CREATE TABLE IF NOT EXISTS \"{DatabaseTableNames.Settings}\" (\"steam\" VARCHAR(32) PRIMARY KEY, \"messages\" BOOLEAN NOT NULL DEFAULT TRUE, \"summary\" BOOLEAN NOT NULL DEFAULT FALSE, \"rankchanges\" BOOLEAN NOT NULL DEFAULT TRUE);");
			if (_modules.WeaponStatsEnabled)
			{
				connection.Execute($"CREATE TABLE IF NOT EXISTS \"{DatabaseTableNames.Weapons}\" (\"steam\" VARCHAR(32) NOT NULL, \"classname\" VARCHAR(64) NOT NULL, \"kills\" INTEGER NOT NULL DEFAULT 0, \"deaths\" INTEGER NOT NULL DEFAULT 0, \"headshots\" INTEGER NOT NULL DEFAULT 0, \"hits\" BIGINT NOT NULL DEFAULT 0, \"shots\" BIGINT NOT NULL DEFAULT 0, \"damage\" BIGINT NOT NULL DEFAULT 0, PRIMARY KEY (\"steam\", \"classname\"));");
				connection.Execute($"CREATE INDEX IF NOT EXISTS \"idx_{DatabaseTableNames.Weapons}_steam\" ON \"{DatabaseTableNames.Weapons}\" (\"steam\");");
			}
			if (_modules.HitStatsEnabled)
				connection.Execute($"CREATE TABLE IF NOT EXISTS \"{DatabaseTableNames.Hits}\" (\"SteamID\" VARCHAR(32) PRIMARY KEY, \"DmgHealth\" BIGINT NOT NULL DEFAULT 0, \"DmgArmor\" BIGINT NOT NULL DEFAULT 0, \"Head\" INTEGER NOT NULL DEFAULT 0, \"Chest\" INTEGER NOT NULL DEFAULT 0, \"Belly\" INTEGER NOT NULL DEFAULT 0, \"LeftArm\" INTEGER NOT NULL DEFAULT 0, \"RightArm\" INTEGER NOT NULL DEFAULT 0, \"LeftLeg\" INTEGER NOT NULL DEFAULT 0, \"RightLeg\" INTEGER NOT NULL DEFAULT 0, \"Neak\" INTEGER NOT NULL DEFAULT 0);");
		}

		private void EnsureSqliteSchema(System.Data.IDbConnection connection)
		{
			connection.Execute($"CREATE TABLE IF NOT EXISTS \"{DatabaseTableNames.Base}\" (\"steam\" TEXT PRIMARY KEY, \"name\" TEXT NOT NULL DEFAULT '', \"value\" INTEGER NOT NULL DEFAULT 0, \"rank\" INTEGER NOT NULL DEFAULT 0, \"kills\" INTEGER NOT NULL DEFAULT 0, \"deaths\" INTEGER NOT NULL DEFAULT 0, \"shoots\" INTEGER NOT NULL DEFAULT 0, \"hits\" INTEGER NOT NULL DEFAULT 0, \"headshots\" INTEGER NOT NULL DEFAULT 0, \"assists\" INTEGER NOT NULL DEFAULT 0, \"round_win\" INTEGER NOT NULL DEFAULT 0, \"round_lose\" INTEGER NOT NULL DEFAULT 0, \"playtime\" INTEGER NOT NULL DEFAULT 0, \"lastconnect\" INTEGER NOT NULL DEFAULT 0, \"game_wins\" INTEGER NOT NULL DEFAULT 0, \"game_losses\" INTEGER NOT NULL DEFAULT 0, \"games_played\" INTEGER NOT NULL DEFAULT 0, \"rounds_played\" INTEGER NOT NULL DEFAULT 0, \"damage\" INTEGER NOT NULL DEFAULT 0);");
			connection.Execute($"CREATE INDEX IF NOT EXISTS \"idx_{DatabaseTableNames.Base}_value\" ON \"{DatabaseTableNames.Base}\" (\"value\" DESC);");
			connection.Execute($"CREATE INDEX IF NOT EXISTS \"idx_{DatabaseTableNames.Base}_visiblerank\" ON \"{DatabaseTableNames.Base}\" (\"rank\");");
			connection.Execute($"CREATE INDEX IF NOT EXISTS \"idx_{DatabaseTableNames.Base}_lastconnect\" ON \"{DatabaseTableNames.Base}\" (\"lastconnect\");");
			connection.Execute($"CREATE TABLE IF NOT EXISTS \"{DatabaseTableNames.Settings}\" (\"steam\" TEXT PRIMARY KEY, \"messages\" INTEGER NOT NULL DEFAULT 1, \"summary\" INTEGER NOT NULL DEFAULT 0, \"rankchanges\" INTEGER NOT NULL DEFAULT 1);");
			if (_modules.WeaponStatsEnabled)
			{
				connection.Execute($"CREATE TABLE IF NOT EXISTS \"{DatabaseTableNames.Weapons}\" (\"steam\" TEXT NOT NULL, \"classname\" TEXT NOT NULL, \"kills\" INTEGER NOT NULL DEFAULT 0, \"deaths\" INTEGER NOT NULL DEFAULT 0, \"headshots\" INTEGER NOT NULL DEFAULT 0, \"hits\" INTEGER NOT NULL DEFAULT 0, \"shots\" INTEGER NOT NULL DEFAULT 0, \"damage\" INTEGER NOT NULL DEFAULT 0, PRIMARY KEY (\"steam\", \"classname\"));");
				connection.Execute($"CREATE INDEX IF NOT EXISTS \"idx_{DatabaseTableNames.Weapons}_steam\" ON \"{DatabaseTableNames.Weapons}\" (\"steam\");");
			}
			if (_modules.HitStatsEnabled)
				connection.Execute($"CREATE TABLE IF NOT EXISTS \"{DatabaseTableNames.Hits}\" (\"SteamID\" TEXT PRIMARY KEY, \"DmgHealth\" INTEGER NOT NULL DEFAULT 0, \"DmgArmor\" INTEGER NOT NULL DEFAULT 0, \"Head\" INTEGER NOT NULL DEFAULT 0, \"Chest\" INTEGER NOT NULL DEFAULT 0, \"Belly\" INTEGER NOT NULL DEFAULT 0, \"LeftArm\" INTEGER NOT NULL DEFAULT 0, \"RightArm\" INTEGER NOT NULL DEFAULT 0, \"LeftLeg\" INTEGER NOT NULL DEFAULT 0, \"RightLeg\" INTEGER NOT NULL DEFAULT 0, \"Neak\" INTEGER NOT NULL DEFAULT 0);");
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
