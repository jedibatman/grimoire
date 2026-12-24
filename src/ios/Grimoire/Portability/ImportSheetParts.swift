// What the Import And Export screen and its two import sheets share: the problem panel, the
// status line, the filled action, and the counts (design, Global Constraints, "Screens" and
// "Messages").
import SwiftUI

/// A problem's title and sentence, its one action, and, for a system error, Details, the only
/// place that shows the error's own words.
struct ProblemPanel: View {
    let problem: PortabilityStrings.Problem
    let action: String
    var details: String?
    let perform: () -> Void

    @State private var showingDetails = false

    var body: some View {
        VStack(spacing: Spacing.md) {
            Image(systemName: "exclamationmark.triangle")
                .font(.typeTitle)
                .foregroundStyle(Color.grimoire.muted)
                .accessibilityHidden(true)
            Text(problem.title)
                .font(.typeHeadline)
                .foregroundStyle(Color.grimoire.textStrong)
                .accessibilityAddTraits(.isHeader)
            Text(problem.message)
                .font(.typeBody)
                .foregroundStyle(Color.grimoire.text)
            FilledButton(title: action, action: perform)
            if let details {
                Button { showingDetails = true } label: {
                    Text(PortabilityStrings.details)
                        .frame(minWidth: Size.controlHeight, minHeight: Size.controlHeight)
                        .contentShape(Rectangle())
                }
                .buttonStyle(.borderless)
                .alert(problem.title, isPresented: $showingDetails) {
                    Button("OK", role: .cancel) {}
                } message: {
                    Text(details)
                }
            }
        }
        .multilineTextAlignment(.center)
        .frame(maxWidth: .infinity)
        .padding(.vertical, Spacing.lg)
    }
}

/// The screen's one filled action.
struct FilledButton: View {
    let title: String
    let action: () -> Void

    @Environment(\.isEnabled) private var isEnabled

    var body: some View {
        Button(action: action) {
            Text(title)
                .foregroundStyle(isEnabled ? Color.grimoire.onAccent : Color.grimoire.muted)
                .frame(maxWidth: .infinity, minHeight: Size.controlHeight)
        }
        .buttonStyle(.borderedProminent)
        .tint(Color.grimoire.accent)
    }
}

/// A spinner with what the running task says of itself, once it says anything. Only this redraws
/// as a task goes on, not the list around it.
struct StatusRow: View {
    let progress: ProgressStatus
    /// Shown in place of the task's own words.
    var text: String?

    var body: some View {
        HStack(spacing: Spacing.md) {
            ProgressView()
            if let text = text ?? progress.text {
                Text(text)
                    .font(.typeSmall.monospacedDigit())
                    .foregroundStyle(Color.grimoire.muted)
            }
        }
        .frame(maxWidth: .infinity, minHeight: Size.controlHeight)
        .accessibilityElement(children: .combine)
    }
}

/// What the owner should know before going on, as the catalog's problem is shown.
struct ImportNotice: View {
    let text: String

    var body: some View {
        Label(text, systemImage: "exclamationmark.triangle")
            .font(.typeSmall)
            .foregroundStyle(Color.grimoire.warningText)
    }
}

/// One of a preview's counts, with an optional caption under its name.
struct CountRow: View {
    let label: String
    let count: Int
    var caption: String?

    var body: some View {
        LabeledContent {
            Text(countText(count))
                .font(.typeBody.monospacedDigit())
        } label: {
            Text(label)
            if let caption { Text(caption) }
        }
        .accessibilityElement(children: .combine)
    }
}

/// One of a preview's issues: an error, which skips its row, or a warning.
struct IssueText: View {
    let text: String
    let isError: Bool

    var body: some View {
        Label(text, systemImage: isError ? "xmark.octagon" : "exclamationmark.triangle")
            .font(.typeSmall)
            .foregroundStyle(isError ? Color.grimoire.dangerText : Color.grimoire.warningText)
    }
}

/// A choice between a few values: segments, or one row each at accessibility sizes, where
/// segments would cut their words.
struct SegmentedChoice<Value: Hashable>: View {
    let label: String
    let options: [(value: Value, title: String)]
    @Binding var selection: Value

    @Environment(\.dynamicTypeSize) private var dynamicTypeSize

    var body: some View {
        let picker = Picker(label, selection: $selection) {
            ForEach(options, id: \.value) { option in
                Text(option.title).tag(option.value)
            }
        }
        .labelsHidden()
        if dynamicTypeSize.isAccessibilitySize {
            picker.pickerStyle(.inline)
        } else {
            picker
                .pickerStyle(.segmented)
                .controlSize(.large)
                .frame(minHeight: Size.controlHeight)
        }
    }
}

extension View {
    /// The look and the rules of both import sheets: their toolbar's Cancel, toasts inside the
    /// sheet, which covers the app's own, and no way out while an import is being saved. The tint
    /// is set because a sheet in a window of its own inherits none.
    func importSheet(title: String, model: PortabilityModel, cancel: @escaping () -> Void) -> some View {
        NavigationStack {
            self
                // The filled action is under the counts: keep it on the first screen if it fits.
                .listSectionSpacing(.compact)
                .scrollContentBackground(.hidden)
                .background(Color.grimoire.bg)
                .safeAreaInset(edge: .bottom) { ToastHost(center: model.toasts) }
                .navigationTitle(title)
                .navigationBarTitleDisplayMode(.inline)
                .toolbar {
                    ToolbarItem(placement: .cancellationAction) {
                        Button("Cancel", action: cancel)
                            .disabled(model.isImporting)
                    }
                }
        }
        .tint(Color.grimoire.accent)
        .interactiveDismissDisabled(model.isImporting)
    }
}
