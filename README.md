# Project Graph · Windows 单屏桌面版

把 Project Graph 的可编辑画布放在 Windows 主显示器的桌面层。按 `Win+D` 回到导图，双击节点编辑文字，打开文件时由 Windows 把对应应用带到前台。Explorer 继续管理任务栏。画布、分组、连线和工程格式沿用 Project Graph。

本分支从上游 **v4.3.8** 的提交 `f42560719c192e3aad6a50033da7743826350e62` 建立。原单屏构建已在 Windows 11 25H2 人工确认 `Win+D` 和中文输入法选词。公开打包方式的复验记录在本仓库的里程碑中。[上游项目](https://github.com/graphif/project-graph) · [上游使用与开发说明](app/README.md) · [单屏复验](https://github.com/ISA-AnXiaoYan/project-graph-desktop/milestone/1)

## 从源码打包

在 Windows x64 准备 Node.js 26+、pnpm 11.3.0、Rust MSVC 工具链、Visual Studio C++ 构建工具、Windows SDK 和 WebView2 Runtime。宿主打包脚本使用 Windows 的 .NET Framework 4.x C# 编译器。在仓库根目录打开 PowerShell，依次执行：

```powershell
pnpm install --frozen-lockfile
$env:LR_APP_VERSION = '4.3.8'
pnpm --filter @graphif/project-graph exec vite build
cargo build --manifest-path app/src-tauri/Cargo.toml --release --locked --features tauri/custom-protocol --bin project-graph
.\windows-desktop\package.ps1
```

如果已有从本分支构建的编辑器，可通过 `package.ps1 -EditorPath <exe路径>` 直接打包。输出目录为 `windows-desktop/out`。该目录中的个人工程会在再次打包时保留。

## 启动和退出

1. 双击输出目录中的 `start.cmd`。宿主将同目录 `bin/project-graph.exe` 的窗口挂到 Explorer 桌面层，并铺满主显示器工作区。
2. 可以在画布内打开已有工程。若希望每次启动使用固定导图，将工程另存为输出目录下的 `Desktop.prg`。已有工程包含相对路径引用时，请一并保留对应的目录结构。
3. 点击右上角的“—”时，桌面编辑器会最小化到任务栏。点击它的任务栏按钮（分组时选择对应预览），或再次运行同目录的 `start.cmd`，即可把同一个窗口挂回主屏桌面。若有其他应用覆盖导图，按 `Win+D` 查看桌面。
4. 使用 `stop.cmd` 退出。宿主先恢复窗口，再请求编辑器正常关闭。若出现保存提示，按需保存。

桌面版沿用原单屏构建的独立应用标识 `local.project-graph.desktop-lab`。宿主实现和打包入口位于 [windows-desktop](windows-desktop/)。

## 后续开发

- 默认分支为 `desktop/windows-single-screen`。标签 `desktop-single-v1` 记录公开源码的首个基线。后续优化从默认分支创建 `feature/<主题>` 或 `fix/<主题>`，通过 PR 合回本 fork。
- 需求和缺陷记录在本仓库 Issues。涉及桌面交互的变更由人工验证，可在对应 Issue 或 PR 中记录 Windows 版本、显示器配置、操作和实际表现。[Issues](https://github.com/ISA-AnXiaoYan/project-graph-desktop/issues) · [项目看板](https://github.com/users/ISA-AnXiaoYan/projects/5)
- 本地开发使用 `origin` 指向本 fork，`upstream` 指向原作者仓库。引入新版时，从桌面分支开 `sync/<上游版本>` 分支，合并指定上游标签并检查桌面挂载、输入和退出行为。保留上游提交历史及作者署名。

上游应用与本目录新增的桌面宿主使用 GPL-3.0。工作区内其他包的许可证见各自目录。[应用许可证](app/LICENSE)
