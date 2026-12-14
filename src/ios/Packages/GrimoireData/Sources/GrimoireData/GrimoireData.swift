// A placeholder until this change's GrimoireData task adds the stores. The package
// bundles catalog-schema.sql, the schema scripts/ios/build-catalog.mjs also reads.
import Foundation

enum GrimoireDataResources {
    static var catalogSchemaURL: URL? {
        Bundle.module.url(forResource: "catalog-schema", withExtension: "sql")
    }
}
