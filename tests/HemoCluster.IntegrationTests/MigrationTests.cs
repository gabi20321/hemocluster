using Dapper;
using Npgsql;

namespace HemoCluster.IntegrationTests;

public sealed class MigrationTests(ApiFixture fixture)
{
    // compared by name, because a migrated table has its newer columns at the end
    private const string SchemaSql = """
        SELECT format('%s.%s %s null=%s default=%s', c.relname, a.attname, format_type(a.atttypid, a.atttypmod),
                      NOT a.attnotnull, pg_get_expr(d.adbin, d.adrelid))
        FROM pg_class c
        JOIN pg_attribute a ON a.attrelid = c.oid AND a.attnum > 0 AND NOT a.attisdropped
        LEFT JOIN pg_attrdef d ON d.adrelid = c.oid AND d.adnum = a.attnum
        WHERE c.relnamespace = 'public'::regnamespace AND c.relkind IN ('r', 'm')
        UNION ALL
        SELECT indexdef FROM pg_indexes WHERE schemaname = 'public'
        UNION ALL
        SELECT format('%s %s', conrelid::regclass, pg_get_constraintdef(oid))
        FROM pg_constraint WHERE connamespace = 'public'::regnamespace
        UNION ALL
        SELECT format('%s %s', matviewname, definition) FROM pg_matviews WHERE schemaname = 'public'
        ORDER BY 1
        """;

    [Fact]
    public async Task Migrating_the_first_schema_gives_the_same_database_as_a_fresh_setup()
    {
        var fresh = await BuildAsync("infra/init.sql");
        var migrated = await BuildAsync(
            ["tests/HemoCluster.IntegrationTests/first-schema.sql", .. ApiFixture.Migrations()]);

        Assert.Contains(fresh, line => line.Contains("USING hnsw (embedding vector_cosine_ops)"));
        Assert.Equal(fresh, migrated);
    }

    private async Task<List<string>> BuildAsync(params string[] files)
    {
        var name = $"schema_{Guid.NewGuid():N}";
        await using (var connection = fixture.Database.CreateConnection())
        {
            await connection.ExecuteAsync($"CREATE DATABASE {name}");
        }

        foreach (var file in files)
        {
            await fixture.RunSqlFileAsync(name, file);
        }

        var settings = new NpgsqlConnectionStringBuilder(fixture.ConnectionString) { Database = name };
        await using var database = new NpgsqlConnection(settings.ConnectionString);
        return [.. await database.QueryAsync<string>(SchemaSql)];
    }
}
