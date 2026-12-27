import AVFAudio
import Combine
import SwiftUI

struct PlaybackOutputSheet: View {
    @Environment(\.scenePhase) private var scenePhase
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var outputs: [PlaybackOutput] = []

    var body: some View {
        ScrollView {
            VStack(spacing: 24) {
                Text("ui.output.title")
                    .font(.title2.bold())
                    .accessibilityAddTraits(.isHeader)

                if outputs.isEmpty {
                    Text("ui.output.none").foregroundStyle(.secondary)
                }
                ForEach(outputs) { output in
                    VStack(spacing: 12) {
                        Image(systemName: output.symbol)
                            .font(.system(size: 40))
                            .frame(width: 88, height: 88)
                            .glassEffect(.regular, in: .circle)
                            .accessibilityHidden(true)
                        Text(verbatim: output.name)
                            .font(.title3.weight(.semibold))
                            .accessibilityIdentifier("playback-output-name")
                        Text("ui.output.current")
                            .font(.subheadline)
                            .foregroundStyle(.secondary)
                    }
                    .transition(.opacity)
                }

                HStack {
                    Text("ui.output.select")
                    Spacer()
                    AudioRoutePicker(tint: .label)
                        .frame(width: 44, height: 44)
                }
                .padding(.horizontal, 16)
                .padding(.vertical, 6)
                .glassEffect(.regular, in: .capsule)

                if outputs.contains(where: { $0.transport == .bluetooth }) {
                    VStack(alignment: .leading, spacing: 8) {
                        Label("ui.output.airpods", systemImage: "airpodspro")
                            .font(.headline)
                        Text("ui.output.guidance")
                            .font(.subheadline)
                            .foregroundStyle(.secondary)
                    }
                    .multilineTextAlignment(.leading)
                    .frame(maxWidth: .infinity, alignment: .leading)
                }
            }
            .multilineTextAlignment(.center)
            .padding(24)
            .padding(.top, 10)
            .frame(maxWidth: 500)
            .frame(maxWidth: .infinity)
        }
        .onAppear(perform: refresh)
        .onChange(of: scenePhase) { _, phase in
            if phase == .active { refresh() }
        }
        .onReceive(NotificationCenter.default.publisher(for: AVAudioSession.routeChangeNotification)
            .receive(on: DispatchQueue.main)) { _ in refresh() }
        .animation(reduceMotion ? nil : .spring(duration: 0.32), value: outputs)
        .sensoryFeedback(.selection, trigger: outputs) { old, new in
            !old.isEmpty && !new.isEmpty
        }
    }

    private func refresh() {
        outputs = AVAudioSession.sharedInstance().currentRoute.outputs.map { port in
            let transport: PlaybackOutput.Transport
            switch port.portType {
            case .bluetoothA2DP, .bluetoothHFP, .bluetoothLE: transport = .bluetooth
            case .headphones: transport = .wiredHeadphones
            case .airPlay: transport = .airPlay
            case .builtInSpeaker, .builtInReceiver: transport = .speaker
            default: transport = .other
            }
            return PlaybackOutput(id: port.uid, name: port.portName, transport: transport)
        }
    }
}
