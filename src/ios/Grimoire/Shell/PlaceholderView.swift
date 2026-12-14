// A tab whose tool is not built yet: its title and one sentence saying so (design, Decision
// 12). Collection shows the collection-unavailable sentence here instead when its store is
// refused. Changes 3 and 5 replace these tabs' content.
import SwiftUI

struct PlaceholderView: View {
    let tab: AppTab
    @Environment(AppModel.self) private var appModel

    var body: some View {
        NavigationStack {
            Text(tab.message(in: appModel) ?? "")
                .font(.typeBody)
                .foregroundStyle(Color.grimoire.muted)
                .multilineTextAlignment(.center)
                .padding(Padding.page)
                .frame(maxWidth: .infinity, maxHeight: .infinity)
                .background(Color.grimoire.bg)
                .navigationTitle(tab.title)
        }
    }
}
