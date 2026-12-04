import { invoke } from "@tauri-apps/api/core";
import { isWindows } from "./platform";

export async function desktopWindowAction(action: "minimize" | "show") {
  return isWindows && await invoke<boolean>("desktop_window_action", { action });
}
