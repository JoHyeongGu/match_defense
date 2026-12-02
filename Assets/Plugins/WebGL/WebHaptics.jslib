mergeInto(LibraryManager.library, {
    WebHaptics_Vibrate: function (durationMs) {
        try {
            var ms = Math.max(5, Math.min(200, durationMs | 0));
            if (typeof navigator !== "undefined" && typeof navigator.vibrate === "function") {
                navigator.vibrate(ms);
                return;
            }
            // Fallback for iOS Safari 17.4+ switch haptic feedback
            if (typeof document !== "undefined" && document.body) {
                var id = "__unity_ios_haptic_switch__";
                var input = document.getElementById(id);
                var label = document.getElementById(id + "_lbl");
                if (!input) {
                    input = document.createElement("input");
                    input.type = "checkbox";
                    input.id = id;
                    input.setAttribute("switch", "");
                    input.style.cssText = "position:fixed;left:-9999px;top:-9999px;opacity:0;pointer-events:none;";
                    label = document.createElement("label");
                    label.id = id + "_lbl";
                    label.htmlFor = id;
                    label.style.cssText = "position:fixed;left:-9999px;top:-9999px;opacity:0;pointer-events:none;";
                    document.body.appendChild(input);
                    document.body.appendChild(label);
                }
                if (label) label.click();
            }
        } catch (e) {
            // Never allow haptics to throw in WebGL
        }
    }
});
