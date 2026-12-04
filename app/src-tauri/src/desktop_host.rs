use std::{env, fs, io, process};
use tokio::process::Command;

#[tauri::command]
pub async fn desktop_window_action(action: String) -> Result<bool, String> {
    if !matches!(action.as_str(), "minimize" | "show") {
        return Err("未知的桌面窗口操作".into());
    }
    let exe = env::current_exe().map_err(|e| e.to_string())?;
    let Some(root) = exe.parent().and_then(|p| p.parent()) else {
        return Ok(false);
    };
    let pid = process::id();
    match fs::read_to_string(root.join("window-state.txt")) {
        Ok(record) if record.lines().next().and_then(|id| id.parse().ok()) == Some(pid) => {}
        Ok(_) => return Ok(false),
        Err(e) if e.kind() == io::ErrorKind::NotFound => return Ok(false),
        Err(e) => return Err(e.to_string()),
    }
    let output = Command::new(root.join("DesktopHost.exe"))
        .arg(action)
        .arg(pid.to_string())
        .creation_flags(0x08000000) // CREATE_NO_WINDOW
        .output()
        .await
        .map_err(|e| e.to_string())?;
    match output.status.code() {
        Some(0) => Ok(true),
        Some(3) => Ok(false), // The process or window no longer matches the desktop session.
        _ => Err(String::from_utf8_lossy(&output.stderr).trim().to_owned()),
    }
}
