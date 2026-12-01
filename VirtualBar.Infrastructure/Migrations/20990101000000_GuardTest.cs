public partial class GuardTest
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "Test", table: "Test");
    }
}
