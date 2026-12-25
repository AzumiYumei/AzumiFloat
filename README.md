# Azumi Float

极简跨平台**常驻浮窗式 TodoList**，核心围绕「持续可见、主动提醒、快速记录、双端实时同步」设计，采用低视觉噪声深色主题。

## 仓库结构

```text
azumi-float/
├── shared/AzumiFloat.Shared/     # .NET 9 共享 DTO、任务排序逻辑与提醒评估器
├── backend/AzumiFloat.Server/    # ASP.NET Core 9 同步服务端（JWT + REST + WebSocket，支持 SQLite / PostgreSQL）
├── windows/AzumiFloat.Windows/   # C# WPF + Win32 API 三态常驻浮窗客户端
├── android/                      # Kotlin + Jetpack Compose + 系统悬浮窗 + Room + AlarmManager 客户端
├── deploy/                       # Dockerfile、docker-compose.yml（PostgreSQL + Server + Caddy HTTPS）与备份脚本
└── tests/AzumiFloat.Tests/       # xUnit 单元测试与服务端 REST/WebSocket 集成测试
```

## 核心特性

- **统一深色视觉规范**：`#17191C` 主背景、`#22252A` 次级面板、`#30343B` 细边框，红/黄/灰（`#D47A79` / `#C6A66C` / `#727D8B`）高/中/低优先级标识。
- **固定排序规则**：所有未完成任务始终展示（不因逾期隐藏），按 `优先级降序 → 截止时间升序（无截止置底）→ 创建时间升序` 排列。
- **Windows 桌面三态浮窗**：展开 / 紧凑 / 边缘收纳，无系统边框、不占任务栏、被动显示不抢焦点（`WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`），支持边缘吸附、多屏位置记忆、透明度调节、全屏应用自动隐藏、开机自启动（`--silent`）、系统托盘及全局快捷键（`Ctrl+Alt+T` 切换、`Ctrl+Alt+N` 快速添加）。
- **Android 系统悬浮窗**：`WindowManager` (`TYPE_APPLICATION_OVERLAY`) 边缘浮标 + 可展开浮窗面板 + 前台服务保活 + `AlarmManager` 到期提醒与通知操作（标记完成 / 稍后10分钟）+ `BOOT_COMPLETED` 恢复 + 桌面 Widget。
- **Local-First 与实时同步**：本地 SQLite/Room 优先写入（断网可用），变更写入持久化队列，联网后批量上传并经 WebSocket 毫秒级推送至其他设备；使用 JWT Access Token + 轮换 Refresh Token。
- **默认提醒策略**：高优先级（提前 1天 / 1小时 / 10分钟，逾期每 30分钟）；中优先级（提前 1小时 / 10分钟，逾期每 2小时）；低优先级（提前 30分钟，默认不重复）。

## 1. 运行同步服务端（本地开发）

默认使用 SQLite（自动建库于 `data/azumi_float.db`）：

```powershell
cd backend/AzumiFloat.Server
dotnet run
```

服务端默认监听 `http://0.0.0.0:5080`，健康检查：`GET http://localhost:5080/health`。

## 2. 服务器部署（Docker Compose + PostgreSQL + Caddy HTTPS）

```bash
cd deploy
cp .env.example .env
# 编辑 .env，填入域名、数据库密码与至少 32 位随机 JWT_SECRET
docker compose up -d --build
```

数据库定期备份可使用 `deploy/scripts/backup-postgres.sh`。

## 3. 运行 / 发布 Windows 浮窗客户端

```powershell
dotnet run --project windows/AzumiFloat.Windows/AzumiFloat.Windows.csproj
```

发布独立可执行文件：

```powershell
dotnet publish windows/AzumiFloat.Windows/AzumiFloat.Windows.csproj -c Release -r win-x64 --self-contained false
```

首次运行在浮窗右上角点击 `⚙` 配置服务器地址（本地联调为 `http://localhost:5080`）并注册/登录账号。

## 4. 构建 / 安装 Android 客户端

```powershell
cd android
.\gradlew.bat :app:assembleDebug
adb install app\build\outputs\apk\debug\app-debug.apk
```

安装后请在系统中开启以下权限以获得完整体验：
1. **悬浮窗权限**（显示在其他应用上层）—— 点击应用顶部提示条跳转开启。
2. **通知权限**与**精确闹钟权限** —— 用于 Deadline 提前/到期提醒。
3. **自启动 / 电池优化白名单**（国产 ROM 建议设置「无限制」），以保证后台悬浮窗与定时提醒稳定运行。

Android 模拟器连接宿主机后端时，默认地址已设为 `http://10.0.2.2:5080`。

## 5. 运行自动化测试

```powershell
# .NET 单元与集成测试
dotnet test AzumiFloat.sln -c Release

# Android 单元测试
cd android
.\gradlew.bat :app:testDebugUnitTest
```
