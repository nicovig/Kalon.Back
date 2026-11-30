using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kalon.Back.Migrations
{
    /// <inheritdoc />
    public partial class AlignContactAddressAndEnterprisePhones : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "address_phone",
                table: "contacts",
                newName: "address_landline_phone");

            migrationBuilder.AddColumn<string>(
                name: "address_mobile_phone",
                table: "contacts",
                type: "text",
                nullable: true);

            migrationBuilder.RenameColumn(
                name: "enterprise_contact_phone",
                table: "contacts",
                newName: "enterprise_contact_mobile_phone");

            migrationBuilder.AddColumn<string>(
                name: "enterprise_contact_landline_phone",
                table: "contacts",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "address_mobile_phone",
                table: "contacts");

            migrationBuilder.DropColumn(
                name: "enterprise_contact_landline_phone",
                table: "contacts");

            migrationBuilder.RenameColumn(
                name: "address_landline_phone",
                table: "contacts",
                newName: "address_phone");

            migrationBuilder.RenameColumn(
                name: "enterprise_contact_mobile_phone",
                table: "contacts",
                newName: "enterprise_contact_phone");
        }
    }
}
