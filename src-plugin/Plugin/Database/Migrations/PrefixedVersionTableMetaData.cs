using FluentMigrator.Runner.VersionTableInfo;

namespace K4Ranks.Database.Migrations;

public sealed class PrefixedVersionTableMetaData : DefaultVersionTableMetaData
{
	public override string TableName => DatabaseTableNames.MigrationVersion;
}
