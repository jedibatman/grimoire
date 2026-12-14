// About Grimoire (design, Decision 12): the brand mark, the version, a one-line description,
// and the Data And Trademarks notices.
import SwiftUI

struct AboutView: View {
    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: Spacing.lg) {
                Image("BrandMark")
                    .accessibilityHidden(true)
                    .clipShape(Circle())
                    .overlay(Circle().stroke(Color.grimoire.brandMarkBorder, lineWidth: 1))
                    .frame(maxWidth: .infinity)

                Text("A personal Magic collection manager.")
                    .font(.typeBody)
                    .foregroundStyle(Color.grimoire.text)

                LabeledContent("Version", value: Bundle.main.appVersion)
                    .font(.typeBody)

                Text("Data And Trademarks")
                    .font(.typeHeading)
                    .foregroundStyle(Color.grimoire.textStrong)
                    .accessibilityAddTraits(.isHeader)
                    .padding(.top, Spacing.md)

                ForEach(AboutNotice.all, id: \.self) { notice in
                    Text(LocalizedStringKey(notice))
                        .font(.typeSmall)
                        .foregroundStyle(Color.grimoire.text)
                        .fixedSize(horizontal: false, vertical: true)
                        .tint(Color.grimoire.link)
                }
            }
            .padding(Padding.panel)
        }
        .background(Color.grimoire.bg)
        .navigationTitle("About Grimoire")
        .navigationBarTitleDisplayMode(.inline)
    }
}
