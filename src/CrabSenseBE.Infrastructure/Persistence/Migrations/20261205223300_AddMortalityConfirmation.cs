// 2026-12-05 22:33 (+07): cột xác nhận chết — migration EF có [Migration] để efbundle nạp lên VPS.
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CrabSenseBE.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261205223300_AddMortalityConfirmation")]
public sealed class AddMortalityConfirmation : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        ALTER TABLE be."CrabMortalityRecords"
            ADD COLUMN IF NOT EXISTS "ConfirmationStatus" character varying(20) NOT NULL DEFAULT 'Confirmed';
        ALTER TABLE be."CrabMortalityRecords"
            ADD COLUMN IF NOT EXISTS "ConfirmedBy" uuid;
        ALTER TABLE be."CrabMortalityRecords"
            ADD COLUMN IF NOT EXISTS "ConfirmedAt" timestamp with time zone;
        """);

    protected override void Down(MigrationBuilder m) => m.Sql("""
        ALTER TABLE be."CrabMortalityRecords" DROP COLUMN IF EXISTS "ConfirmedAt";
        ALTER TABLE be."CrabMortalityRecords" DROP COLUMN IF EXISTS "ConfirmedBy";
        ALTER TABLE be."CrabMortalityRecords" DROP COLUMN IF EXISTS "ConfirmationStatus";
        """);
}
