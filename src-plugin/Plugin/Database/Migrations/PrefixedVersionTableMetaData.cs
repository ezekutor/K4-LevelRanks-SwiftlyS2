using FluentMigrator.Runner.Conventions;
using FluentMigrator.Runner.Initialization;
using FluentMigrator.Runner.VersionTableInfo;
using Microsoft.Extensions.Options;

namespace K4Ranks.Database.Migrations;

/// <summary>
/// Prefix-aware FluentMigrator version table metadata.
/// Discovered via VersionTableMetaData attribute during runner scanning.
/// </summary>
[VersionTableMetaData]
public sealed class PrefixedVersionTableMetaData : DefaultVersionTableMetaData
{
	public PrefixedVersionTableMetaData(IConventionSet conventionSet, IOptions<RunnerOptions> runnerOptions)
		: base(conventionSet, runnerOptions)
	{
	}

	public override string TableName => DatabaseTableNames.MigrationVersion;
}
