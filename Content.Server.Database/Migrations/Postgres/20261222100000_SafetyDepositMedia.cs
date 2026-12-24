using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Content.Server.Database.Migrations.Postgres;

[DbContext(typeof(PostgresServerDbContext))]
[Migration("20261222100000_SafetyDepositMedia")]
public sealed class SafetyDepositMedia : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable("safety_deposit_parts", columns: table => new
        {
            item_id = table.Column<int>(nullable: false),
            part = table.Column<int>(nullable: false),
            size = table.Column<int>(nullable: false),
            data = table.Column<byte[]>(nullable: false),
        }, constraints: table =>
        {
            table.PrimaryKey("PK_safety_deposit_parts", row => new { row.item_id, row.part });
            table.ForeignKey("FK_safety_deposit_parts_item", row => row.item_id,
                "wayfarer_safety_deposit_box_item", "wayfarer_safety_deposit_box_item_id",
                onDelete: ReferentialAction.Cascade);
        });
    }

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable("safety_deposit_parts");
}
