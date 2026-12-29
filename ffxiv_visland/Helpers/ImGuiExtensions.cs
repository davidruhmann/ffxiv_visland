using Dalamud.Bindings.ImGui;

namespace visland.Helpers;

internal static class ImGuiExtensions {
    extension(ImGui) {
        public static void TextV(string text) {
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(text);
        }
    }
}
