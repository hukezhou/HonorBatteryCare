# scrcpy 定制说明（BatteryCare 内置底部三键条与标题栏）

本目录的 `scrcpy-5.0.1` 是 Genymobile/scrcpy `v5.0.1` 的源码，额外加入了绘制在 scrcpy 自己窗口内部底部的导航条、自绘标题栏及标题栏音源切换（完整改动补丁见 `batterycare-navbar.patch`）：

- 底部大号三键条：返回（BACK）、主页（HOME）、多任务（APP_SWITCH）。条高约 40 点（200% 缩放约 80px），图标约 16 点。
- 鼠标点击/悬停由 scrcpy 客户端直接处理，通过 scrcpy 自己的控制通道发送按键，不依赖 adb 注入。
- 不创建任何外部窗口；手机端的系统导航方式不变。窗口布局为“自绘标题栏 + 手机画面区域 + 底部三键条”：手机画面只在中间区域等比居中绘制，缩放/最大化/全屏时三键条不会覆盖画面。
- 自绘标题栏（Win32 无边框 + DWM 圆角/阴影 + 子类化窗口过程）：音源切换、图钉、最小化、最大化/还原、关闭五个按钮风格一致；支持标题栏拖动、双击最大化/还原、边缘缩放。
  - 音源切换图标位于图钉左侧：扬声器加声波表示电脑端播放（默认），手机加声波表示留在手机端；每次启动投屏默认电脑端播放，不持久化。
  - 图钉位于最小化左侧，实心表示 always on top，空心表示普通窗口；直接切换当前投屏窗口的 `WS_EX_TOPMOST` 状态，并通过 `WM_WINDOWPOSCHANGED` 刷新图标；BatteryCare 不再提供置顶复选框或同步配置。
- 音源切换为互斥切换，不会同时出声：主投屏进程在启用定制标题栏且音频可播放时不建立自身音频流；默认启动隐藏的纯音频子进程（`--no-video --no-window --no-control --audio-source=output`）由电脑播放，点击图标切到手机端时终止该子进程、电脑静音且手机恢复自身播放，再次点击则重新启动隐藏子进程。切换不会关闭、重启或闪烁主投屏窗口，也不使用 Android 13 的 `--audio-dup`。
- 隐藏音频子进程使用 `CREATE_NO_WINDOW` 且没有窗口，其 stdout/stderr 转发到主进程（最终进入 BatteryCare 的 `scrcpy.log`）；通过 Windows Job Object（`JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`）绑定主进程，主窗口关闭或主进程异常退出时自动结束；子进程意外退出会通过观察线程通知主线程并自动把图标恢复为手机端。
- 正常投屏（USB 或无线，有视频、有控制、非 borderless、音频源为默认 output 且音频播放开启）时启用定制窗口、底部条和音源切换；相机模式、OTG、`--no-control`、`--borderless`、`--no-audio`、`--no-audio-playback`、录制、鼠标捕获模式、设备断开时不显示三键条，音频未由标题栏接管时保持官方 scrcpy 原生行为。
- 无线投屏由 BatteryCare 侧通过 `adb tcpip 5555` / `adb connect` 管理，定制 scrcpy 只接收 `-s IP:端口`，无需额外源码改动；无线模式下标题栏、音源切换、底部三键条和隐藏音频子进程与 USB 行为一致。
- 中文/Unicode 输入法支持（仅客户端改动，不重新编译 `scrcpy-server`）：
  - 电脑输入法提交的非 ASCII 文本（中文、全角标点、emoji、带重音字母等）不再走 Android 虚拟键盘 `KeyCharacterMap`（该方法对中文等字符会失败并在日志中报 `Could not inject char u+...`），而是复用客户端已有的 `SET_CLIPBOARD`（`paste=true`）通道设置 UTF-8 文本并发送 `KEYCODE_PASTE`；英文/空格仍走原始按键事件，数字/ASCII 标点仍走 `INJECT_TEXT`，`--keyboard=uhid`、`--raw-key-events` 等显式模式保持官方语义。
  - 客户端会把 30ms 内连续到达的 IME 文本事件合并为一次粘贴，并保持相邻粘贴至少 80ms 间隔；在等待间隔期间到达的按键/鼠标点击/触摸事件会短暂排队，待文本粘贴发送后再按原顺序处理，避免“中文后立刻回车/退格”顺序颠倒，也避免连续粘贴互相覆盖剪贴板导致丢字或重复。
  - 客户端记录最近注入的文本（3 秒内、保留最近 8 条），在接收线程中忽略设备剪贴板回传的相同内容，避免中文注入把电脑剪贴板覆盖成注入片段；手机端剪贴板最终会保留最近一次中文输入片段，这是复用剪贴板粘贴通道的代价。
  - 兼容性：在荣耀 NOH-AN00（Android 12）系统设置搜索框实测通过（中文/全角标点/emoji/中英混合、80 字长文本、中文后立即退格、两次连续提交并立即退格、20–60ms 多组间隔，电脑剪贴板保持不变）；个别不响应 `KEYCODE_PASTE` 的自定义输入框可能无法输入，可在手机端长按粘贴或手动输入。

## 修改的文件

- 新增 `app/src/nav_bar.c`、`app/src/nav_bar.h`：大号三键条绘制（SDL3 渲染，DPI 缩放）与命中区域计算；图标由程序运行时按 SDF 生成抗锯齿纹理。
- 新增 `app/src/titlebar.c`、`app/src/titlebar.h`：自绘标题栏、音源切换/图钉/最小化/最大化/还原/关闭图标与命中区域、Win32 无边框样式与消息子类（拖动、缩放、双击最大化、DWM 圆角、主题读取、GDI 标题文字）。
- 新增 `app/src/audio_output.c`、`app/src/audio_output.h`：隐藏音频子进程的启动/停止、参数构造、标准输出转发、Job Object 绑定、退出观察与生命周期清理。
- `app/src/screen.c`、`app/src/screen.h`：窗口布局改为标题栏 + 手机画面区域 + 底部三键条；取消固定宽高比锁，缩放时视频在中间区域等比居中；计算初始/适配/像素完美窗口尺寸时计入标题栏和底栏；拦截标题栏/底栏鼠标事件，处理音源切换、图钉、最小化、最大化/还原、关闭及标题栏拖动/双击；接入音频子进程状态刷新与图标同步；处理输入法文本缓冲的定时刷出事件并在退出时清理。
- `app/src/scrcpy.c`：定制标题栏启用且音频可播放时关闭主进程自身音频流，并把设备序列号和音频接管标志传给 `sc_screen`，由隐藏音频子进程负责电脑端播放。
- `app/src/input_manager.c`、`app/src/input_manager.h`：新增 `sc_input_manager_press_nav()`，复用 `send_keycode()` 发送 `AKEYCODE_BACK` / `AKEYCODE_HOME` / `AKEYCODE_APP_SWITCH`；增加 IME 文本缓冲合并、30ms 刷出定时、80ms 最小粘贴间隔、等待期间输入事件的延迟队列、断开/销毁清理。
- `app/src/keyboard_sdk.c`：非 ASCII 文本（含中文、emoji、全角标点等）改走 `SC_CONTROL_MSG_TYPE_SET_CLIPBOARD`（`paste=true`）注入；修复 ASCII 判断中的有符号字符问题，英文/数字/标点及显式键盘模式行为不变。
- `app/src/receiver.c`、`app/src/receiver.h`、`app/src/controller.c`、`app/src/controller.h`：记录最近通过剪贴板注入的文本并在接收线程中忽略设备剪贴板回传的相同内容，避免覆盖电脑剪贴板；提供 `sc_controller_suppress_clipboard_echo()` 供输入层调用。
- `app/src/events.h`：新增标题栏重绘事件、音频输出状态变化事件与输入法文本刷出事件。
- `app/meson.build`：加入 `src/audio_output.c`、`src/nav_bar.c`、`src/titlebar.c`，Windows 下链接 `user32`、`gdi32`、`dwmapi`。

## 构建

本机工具链位于 `C:\msys64`（MSYS2 MinGW64）：

- 依赖包：`mingw-w64-x86_64-gcc`、`mingw-w64-x86_64-meson`、`mingw-w64-x86_64-make`、`mingw-w64-x86_64-pkgconf`、`mingw-w64-x86_64-sdl3`、`mingw-w64-x86_64-ffmpeg`。
- 不重新编译 `scrcpy-server`，使用原发行包里的 5.0.1 服务端；`-Dusb=false` 关闭 OTG/USB HID 功能（本机 MSYS2 仓库没有 libusb 包；普通 USB 调试投屏不受影响）。

在 MSYS2 MinGW64 环境中构建（或在普通 PowerShell 中把 `C:\msys64\mingw64\bin` 放到 `PATH` 最前面）：

```bash
cd /d/opencode/小程序小工具/荣耀电脑管家功能剥离/scrcpy-src/scrcpy-5.0.1
export PATH=/mingw64/bin:$PATH
meson setup ../build-win64 --buildtype=release --strip -Dcompile_server=false -Dusb=false -Dportable=true
ninja -C ../build-win64
```

生成的客户端为 `scrcpy-src/build-win64/app/scrcpy.exe`，部署到 `scrcpy/scrcpy-win64-v5.0.1/scrcpy.exe`。部署时使用发行包原有 DLL 和 `scrcpy-server`；原始客户端备份在 `scrcpy-src/original/scrcpy-5.0.1-original.exe`。
