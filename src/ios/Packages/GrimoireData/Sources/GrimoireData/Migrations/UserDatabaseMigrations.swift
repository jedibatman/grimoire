// The ordered list of user database migrations (design, Decision 8). Each change appends
// only its own lines, one per migration, in identifier order, from its reserved block:
// this change 0001-0009, change 3 0010-0019, change 4 0020-0029, change 5 0030-0039.
public enum UserDatabaseMigrations {
    public static let all: [UserMigration] = [
        Migration0001Copies.migration,
        Migration0002AppState.migration,
        Migration0010CatalogPrintOverlay.migration,
        Migration0011CatalogRefreshRuns.migration,
        Migration0012RecentCardViews.migration,
    ]
}
