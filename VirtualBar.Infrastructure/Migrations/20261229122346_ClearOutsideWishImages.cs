using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VirtualBar.Infrastructure.Migrations
{
    /// <summary>
    /// Clears the image addresses that a wish could be given before #297, when it took any text. Data only: no schema
    /// change. Approved by the repository owner (label <c>db-destructive-approved</c>).
    /// </summary>
    public partial class ClearOutsideWishImages : Migration
    {
        /// <summary>
        /// Clears the <c>ImageUrl</c> of every wish, removed ones too, unless it is an image uploaded for a wish: a file
        /// name straight under <c>/uploads/wishlist/</c>, no deeper path, no <c>..</c>, as <c>UploadFolder.IsFileUrl</c>
        /// checks it. The wish itself stays. Public so the HTTP tests can run it against rows on SQL Server
        /// (<c>WishImageCleanupTests</c>).
        /// </summary>
        public const string CleanupSql =
            """
            UPDATE [WishListItems]
            SET [ImageUrl] = NULL,
                [UpdatedAt] = SYSUTCDATETIME()
            WHERE [ImageUrl] IS NOT NULL
              AND NOT ([ImageUrl] LIKE '/uploads/wishlist/_%'
                       AND [ImageUrl] NOT LIKE '/uploads/wishlist/%[/\:]%'
                       AND [ImageUrl] NOT LIKE '%..%');
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(CleanupSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Nothing to undo: the cleared addresses are gone, and they are what #297 removed.
        }
    }
}
