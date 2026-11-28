using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Isg.Api.Data.Migrations
{
    /// <summary>
    /// İşlem kaydını veritabanı düzeyinde değiştirilemez yapar: audit_log üzerinde UPDATE, DELETE ve
    /// TRUNCATE tetikleyici ile reddedilir. Uygulama katmanındaki korumaya ek bir savunma hattıdır.
    /// </summary>
    public partial class AuditLogProtection : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION audit_log_immutable() RETURNS trigger AS $$
                BEGIN
                    RAISE EXCEPTION 'audit_log kayıtları değiştirilemez veya silinemez';
                END;
                $$ LANGUAGE plpgsql;

                CREATE TRIGGER audit_log_no_update_delete
                    BEFORE UPDATE OR DELETE ON audit_log
                    FOR EACH ROW EXECUTE FUNCTION audit_log_immutable();

                CREATE TRIGGER audit_log_no_truncate
                    BEFORE TRUNCATE ON audit_log
                    FOR EACH STATEMENT EXECUTE FUNCTION audit_log_immutable();
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS audit_log_no_truncate ON audit_log;
                DROP TRIGGER IF EXISTS audit_log_no_update_delete ON audit_log;
                DROP FUNCTION IF EXISTS audit_log_immutable();
                """);
        }
    }
}
