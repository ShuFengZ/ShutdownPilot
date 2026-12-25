# ShutdownPilot

定时关机的小工具：倒计时、指定时刻、每天固定时刻、每周固定时刻四种方式，关机动作交给 Windows 执行，
**关掉本程序倒计时照样生效**。
WPF / .NET Framework 4.8，零第三方依赖，绿色免安装。
**需要管理员账户**（启动时一次 UAC 提权）：每日/每周任务按「不管用户是否登录都要运行 + 最高权限」注册，
非提权进程注册会被系统拒绝（实测）。

## 功能

- **倒计时**：从现在起 N 小时 N 分后关机，带 30 分钟 / 1 小时 / 1.5 小时 / 2 小时 / 3 小时快捷项
- **指定时刻**：到某个时间点关机，只执行一次（该时刻今天已过则自动按明天算）
- **每天固定时刻**：写入 Windows 计划任务，本程序没运行、甚至重启过电脑也照样生效；
  未登录 / 注销后也照常执行（S4U 登录类型，不存储密码）；
  到点前 5 分钟 Windows 会弹出**系统级**关机提示，不依赖本程序是否在运行；
  电脑处于睡眠时到点会被自动唤醒，用电池供电也照常执行
- **每周固定时刻**：只在选定的星期几（如每周五）关机，同样写入 Windows 计划任务，
  唤醒 / 电池 / 系统提示等行为与每日模式完全相同
- 每日/每周计划任务有**独立的状态显示与删除按钮**：界面实时查询 Windows 里任务是否真的存在，
  一键删除；即使本地状态文件丢了，残留的任务也能从这里清掉
- 关机由系统执行：倒计时一旦设置就脱离本程序，退出程序、重启后再打开都能读回剩余时间
- **托盘常驻**：托盘图标上直接显示剩余分钟数，不用点开就能看到还剩多久
- **关机前提醒**：到期前 5 / 10 / 15 / 30 分钟弹气泡提醒（也可关掉）
- 托盘右键菜单：打开主窗口 / **延后 10 分钟** / **取消关机** / 退出
- 单实例：重复启动不会出现两份程序抢同一个关机计划
- 关窗口只是收到托盘，不退出进程；真正退出走托盘菜单的「退出」（首次收到托盘时会弹气泡说明）
- **退出前确认**：若还有计划在生效，会询问是否一并取消，避免把「每天自动关机」遗留在别人的电脑上；
  默认选中【否】，直接回车会保留计划
- 点【应用】会先弹出确认框，写明将要安排的关机，确认后才生效（默认按钮为【否】）；
  刚打开时默认不选中任何定时方式

## 运行要求

- Windows 10 / 11（Win10 1903+ 自带 .NET Framework 4.8；更老系统需另装 4.8 运行时）
- **管理员账户**，启动时一次 UAC 同意。原因：每日任务用 S4U + 最高权限注册，
  实测非提权进程注册这两项中的任何一项都会「拒绝访问」
- 「每天/每周固定时刻」依赖任务计划程序（Task Scheduler）服务正常运行

## 构建与运行

```bash
dotnet build -c Release
# 产物：bin\Release\net48\ShutdownPilot.exe（ShutdownPilot.exe.config 可选，见「在别人的电脑上测试」）
```

每次 Release 构建还会自动归档一份带时间戳的副本到 `builds\ShutdownPilot-yyyyMMdd-HHmmss.exe`
（连同 `.exe.config` 和 `.pdb`），**只保留最新一份**，旧的归档自动删除。
增量空构建（exe 没变）不会重复归档；Debug 构建不归档。`builds\` 已加入 .gitignore。
归档由 csproj 里的 `ArchiveTimestampedBuild` Target 完成，VS 和 dotnet CLI 构建都生效。

也可用 Visual Studio 2022 直接打开 `ShutdownPilot.sln` 构建。
项目为 SDK 风格 csproj：`net48` + `UseWPF` + `UseWindowsForms`（托盘 NotifyIcon 需要），
`LangVersion=latest`、`Nullable=enable`、`ImplicitUsings=enable`，
`AnyCPU / Prefer32Bit=false`（避免 WOW64 文件系统重定向），
`ApplicationManifest=app.manifest`（`requireAdministrator`，见「技术备注」）。

## 使用方法

### 设置关机

1. 双击 `ShutdownPilot.exe`
2. 在【定时方式】里四选一：
   - **倒计时**：选快捷项，或自己填小时 / 分钟
   - **指定时刻**：填 `HH:mm`，例如 `23:30`
   - **每天固定时刻**：填 `HH:mm`，会创建一条 Windows 计划任务
   - **每周固定时刻**：选星期几 + 填 `HH:mm`，只在选定的那一天关机
3. 按需调整【关机前提醒】的提前量（改动后立即生效，不用点【应用】）
4. 点【应用】，在确认框里核对将要安排的关机后选【是】

设置成功后，顶部状态区开始实时倒数，托盘图标变成剩余分钟数。

> 注意：点【应用】后 **Windows 会立刻弹出一个系统级的关机提示框**，这是系统行为，
> 告诉你关机已被安排。可以点掉它，不影响倒计时。

### 取消 / 延后

- 主窗口点【取消关机】，或托盘右键 →【取消关机】
- 想再等等：托盘右键 →【延后 10 分钟】（从当前时刻重新计时 10 分钟）

【取消关机】**始终可点**，一次清掉两样东西：

1. 系统里待执行的关机（倒计时 / 指定时刻），也顺带撤销其它程序设置的关机
2. Windows 里的每日关机计划任务

这两个动作都是幂等的（没有待执行关机时 `shutdown /a` 返回 `1116`，按成功处理），
所以点下去不会误伤。设计上**不依赖本地状态文件** —— 即使 `state.json` 丢失，
只要系统里还有东西，就能被取消掉。

### 删除每日/每周计划任务

选【每天固定时刻】或【每周固定时刻】，面板下方都会显示 Windows 里这条计划任务的**真实状态**
（以查询系统的结果为准，不看本地记录），后面跟着【删除计划任务】按钮：

- 显示「已存在」→ 按钮可点，点击确认后从 Windows 计划任务程序中彻底删除
- 显示「未创建」→ 按钮置灰

即使本程序的状态文件丢失（或任务是在别处创建的），只要 Windows 里还有这条任务，
这里都能查到并删除。顶部状态区也会在这种情况下提示「存在自动关机计划任务」，
而不是错误地显示「未设置关机计划」。

### 在 Windows 任务计划程序里查看

「每天/每周固定时刻」落地的计划任务可以直接在系统里看到：

1. 按 **Win + R**，输入 `taskschd.msc`，回车
   （或在开始菜单搜索「任务计划程序」；或 Win+X → 计算机管理 → 系统工具 → 任务计划程序）
2. 左侧树：**任务计划程序(本地)** → **任务计划程序库**（就是根节点，本项目不建子文件夹）
3. 中间列表找到 **`ShutdownPilot-DailyShutdown`**，双击打开属性

属性对话框里重点看三个选项卡：

| 选项卡 | 能看到什么 |
|---|---|
| **常规** | 选中「不管用户是否登录都要运行」+「不存储密码」+「使用最高权限运行」（S4U + HighestAvailable），未登录 / 注销后也执行 |
| **触发器** | 每日/每周的触发时刻。注意这里显示的是**目标时刻减 5 分钟**（设了每天 14:30，这里看到的是 14:25），不是设错了；每周模式目标在 00:00~00:04 时，触发的星期还会比目标早一天（周一 00:03 → 周日 23:58） |
| **操作** | 启动程序 `C:\Windows\System32\shutdown.exe`，参数 `/s /t 300 /c "ShutdownPilot 每日计划关机，打开 ShutdownPilot 可取消"` |
| **条件** | 底部「电源」一组：本项目创建的任务**取消了**「只有在计算机使用交流电源时才启动此任务」和「如果计算机改用电池电源，则停止」（`schtasks` 默认是勾上的），用电池也照常触发；「唤醒计算机运行此任务」是勾上的 |

> 不要随手点右侧「操作」面板里的 **【运行】**：它会立刻执行任务里的命令，开始 5 分钟关机倒计时。
> 误点了可以在本程序里点【取消关机】，或在 cmd 里执行 `shutdown /a`。

不想开图形界面的话，在 **cmd**（不是 Git Bash）里：

```text
schtasks /Query /TN ShutdownPilot-DailyShutdown /V /FO LIST
```

能看到下次运行时间、上次运行结果等。Git Bash 会把 `/Query` 这类以 `/` 开头的参数改写成路径，
报出和实际情况无关的错误（见下文「技术备注」）。

### 关机前的提醒

到达提前量（默认 5 分钟）时托盘弹一次气泡提醒。此时右键托盘图标可以取消或延后。
**请留意这个提醒** —— 倒计时到期时 Windows 会强制关闭程序，未保存的文档会丢失（见下文）。

每日/每周模式额外还有一层**不依赖本程序**的提醒：计划任务提前 5 分钟触发并带 300 秒倒计时，
Windows 自己会弹出系统级的关机提示框。本程序没运行时只有这一层，托盘气泡不会出现。

## 工作原理

### 四种方式的落地机制

| 方式 | 实现 | 关掉程序后 |
|---|---|---|
| 倒计时 | `shutdown.exe /s /t <秒数> /c "ShutdownPilot 计划关机"` | ✅ 依然生效 |
| 指定时刻 | 同上，只是先算出距目标时刻的秒数 | ✅ 依然生效 |
| 每天固定时刻 | 生成任务 XML，用 `schtasks /Create /TN "ShutdownPilot-DailyShutdown" /XML <临时文件> /F` 注册。任务动作是 `shutdown.exe /s /t 300 /c "说明"`，触发时刻为目标时刻**减 5 分钟**，启用「到点唤醒」且不受电池限制 | ✅ 依然生效 |
| 每周固定时刻 | 同上，只是任务 XML 用 `ScheduleByWeek` 指定星期几（每日/每周共用同一条任务，互相覆盖）；目标在 00:00~00:04 时触发星期回退一天 | ✅ 依然生效 |

倒计时和指定时刻本质是同一件事：**在设置的那一刻就把秒数交给了系统**，之后由 Windows
负责倒计时和执行。所以程序本身不需要一直开着，关掉、重启都不影响。

取消则是 `shutdown.exe /a`；每日/每周模式则是删除那条计划任务（两种模式共用同一条任务）。

每日/每周模式的计划任务**比目标时刻提前 5 分钟触发**（`DailyTaskService.LeadMinutes`），并带 300 秒倒计时：
Windows 会在 HH:mm − 5 弹出**系统级**的关机提示框（即使本程序没在运行），到 HH:mm 执行关机。
这样关机前的警告不再只依赖托盘气泡 —— 气泡只有本程序在运行时才有，而且容易被忽略。

任务还启用了「唤醒计算机运行此任务」并取消了两条电池限制：电脑处于**睡眠**时到点会被自动唤醒执行，
用电池供电时也照常执行。之所以用 XML 注册而不是 `schtasks /Create` 的命令行参数，就是因为这几项设置
在命令行里没有对应的开关。登录类型为 **S4U**（「不管用户是否登录都要运行」+「不存储密码」），
并以**最高权限**运行：注销 / 未登录（比如重启后停在登录界面）也照常执行；
关机是本地操作，不受 S4U「只能访问本地资源」的限制。代价是程序要提权运行（启动时一次 UAC），
账户必须是管理员。

### 状态记录

程序把当前计划（方式、到期时刻、提醒设置等）写在：

```
%LocalAppData%\ShutdownPilot\state.json
```

重新打开程序时读回来还原界面和托盘显示。写入时先落 `.tmp` 再替换，避免写一半崩溃
留下损坏的文件。

### 自愈机制

- **到点但电脑还活着**：说明系统倒计时已被 `shutdown /a` 取消（或关机被其它程序阻止），
  程序自动清空计划，不会让界面一直卡在 `00:00:00`
- **每日/每周模式的计划任务被手动删掉**：下次启动时自动补建（每周模式按保存的星期几补建）

### 健壮性设计

- `shutdown.exe` / `schtasks.exe` 一律用 `%SystemRoot%\System32` 下的**绝对路径**调用，
  不依赖 PATH，避免被同名的恶意程序抢先
- `shutdown /a` 在没有待执行关机时返回退出码 `1116`，按成功处理（用户可能已经手动取消过）
- 单实例互斥体：第二个实例直接退出
- 托盘图标每分钟才重绘一次（文字变化时才重建），GDI 句柄用完立即 `DestroyIcon` 释放，
  避免长时间挂着泄漏句柄

## 项目结构

```
ShutdownPilot.csproj / ShutdownPilot.sln
app.ico                       应用图标（7 尺寸 16~256；ApplicationIcon 嵌入 exe + Resource 供窗口标题栏）
app.manifest                  requireAdministrator 提权清单（S4U + 最高权限的任务注册需要提权）
App.xaml(.cs)                 单实例 Mutex、托盘与服务装配、关窗不退出
MainWindow.xaml(.cs)          主界面（代码后置，中文界面）
Models/
  AppState.cs                 ScheduleMode 枚举 + 可序列化的状态对象
  WeekdayText.cs              星期几中文文案与 ComboBox 下标换算
Services/
  ShutdownService.cs          shutdown.exe 封装（安排 / 取消，返回退出码）
  DailyTaskService.cs         schtasks.exe 封装（每日/每周计划任务：XML 注册 / 删 / 查，含到点唤醒）
  ScheduleService.cs          调度核心：每秒计时、提前提醒、状态自愈、界面文字
  StateStore.cs               state.json 读写（临时文件替换写入）
  TrayService.cs              托盘图标（GDI+ 实时绘制剩余时间）+ 右键菜单 + 气泡
  NativeMethods.cs            DestroyIcon
```

## 在别人的电脑上测试

### 测试前

- 确认目标机是 **Windows 10 1903+ / Windows 11**，自带 .NET Framework 4.8；更老的系统要先装 4.8 运行时
- 只需要 `bin\Release\net48\ShutdownPilot.exe` 一个文件，不用安装。
  `ShutdownPilot.exe.config` 可带可不带：它只声明「需要 .NET Framework 4.8」，不带时程序照样运行，
  区别仅在没装 4.8 的老系统上 —— 带了会得到清晰的「请安装 4.8」提示，不带则是含义不明的报错。
  Win10 1903+ / Win11 自带 4.8，发给这类机器只传 exe 即可
- 程序**需要管理员账户**，启动时一次 UAC 同意（每日/每周任务的 S4U + 最高权限注册需要提权，见「技术备注」）

### 测试时务必注意

- **倒计时、指定时刻和每日模式都会强制关闭程序**（`shutdown /t` 大于 0 时 Windows 隐含 `/f`；
  每日模式用的是 `/t 300`）。
  测试前先把测试机上其它程序的未保存内容存盘，否则可能丢数据
- 首次测试建议用 **1 分钟倒计时**，观察系统提示框和托盘图标，然后立刻点【取消关机】
- 不要为了测试而设置很长的倒计时然后忘记——测试机会真的关机

### 测试后必须清理（很重要）

程序会在系统里留下几样东西，测完请清干净：

| 残留 | 怎么清 |
|---|---|
| Windows 计划任务 `ShutdownPilot-DailyShutdown` | 程序里【每天固定时刻】→【删除计划任务】；或命令行 `schtasks /Delete /TN ShutdownPilot-DailyShutdown /F` |
| 待执行的系统关机 | 程序里点【取消关机】；或 `shutdown /a` |
| 配置目录 `%LOCALAPPDATA%\ShutdownPilot\` | 直接删除整个文件夹即可 |

最省事的做法：**退出程序时选【是】**（退出前会询问是否取消计划）。

### 一键自检

测试前后可以用这一条命令确认系统是干净的：

```powershell
schtasks /Query /TN ShutdownPilot-DailyShutdown; shutdown /a
```

两条都没有输出/报「找不到」即为干净。

## 已知限制

- **超过 0 秒的倒计时会强制关闭程序**：这是 `shutdown /t` 的系统行为——`/t` 大于 0 时
  Windows 隐含 `/f`，所有程序被强制结束，未保存的文档直接丢失，没有提示。
  程序无法绕开，只能靠到期前的提醒来降低风险。
- **无法查询「系统当前是否有待执行的关机」**：Windows 没有提供这样的接口。如果用户自己在
  cmd 里敲了 `shutdown /a`，界面仍会显示倒计时，直到到期时程序发现电脑还活着才自动清空。
  也因为这个限制，程序无法在界面上区分「系统里有倒计时但本地记录丢了」这种情况，
  所以【取消关机】做成始终可点的幂等操作
- **每日/每周模式不支持「今晚跳过」/「本周跳过」**：删除计划任务是**整条删掉**，下次要恢复得重新设置。
  也不支持【延后 10 分钟】——计划任务到点即关，没有延后的余地。
- 每日/每周计划任务用 S4U + 最高权限，**未登录 / 注销后也执行**；代价是程序本身需要管理员账户、
  启动时一次 UAC，普通账户跑不了
- 电脑处于**睡眠**时到点会被唤醒执行（依赖电源计划里的「允许使用唤醒定时器」，
  部分笔记本的节能计划可能关闭了它）；**完全关机 / 休眠**时无法唤醒，错过的触发**不会补跑**
  （有意如此 —— 补跑等于用户一开机 / 开盖就被告知 5 分钟后关机）。
  休眠能否被唤醒取决于固件是否支持 RTC 唤醒、是否接交流电，与登录类型 / 权限无关 ——
  「不管用户是否登录都要运行 + 最高权限」改变不了这一点
- 只做**关机**，不支持重启、休眠、睡眠、注销。
- 关机提醒是托盘气泡，如果系统开了「专注助手 / 勿扰」可能看不到。每日模式不受此影响 ——
  它的提醒是 Windows 自己弹的系统级提示框
- **每日模式在 HH:mm − 5 ～ HH:mm 之间设置，当天不会生效**：计划任务的触发时刻已经过了，
  要到第二天才开始。比如 14:27 设置「每天 14:30」，今天是不会有动静的
- **每周模式在目标星期当天的 HH:mm − 5 ～ HH:mm 之间设置，要等下周才生效**：
  代价比每日模式更大 —— 比如周五 14:27 设置「每周五 14:30」，本周五不会有动静，下周五才开始。
  目标在 00:00~00:04 时触发星期回退一天，同理（周日 23:58 之后设置「周一 00:03」也要等下周）
- 每日模式从「到点立即关机」（`/t 0`）改成了「提前 5 分钟开始倒计时」（`/t 300`），
  代价是 `/t` 大于 0 隐含 `/f`：到点会强制关闭程序，不再给未保存的程序弹「阻止关机」的机会。
  这是有意的取舍 —— 用 5 分钟的系统提示，换掉原来静默的到点关机
- 程序未签名：首次运行可能触发 SmartScreen，需「更多信息 → 仍要运行」。

## 维护者验证

```powershell
# 查看当前待执行的关机（无计划时返回 1116）
shutdown /a

# 查看每日计划任务是否存在
schtasks /Query /TN "ShutdownPilot-DailyShutdown"

# 查看程序状态文件
Get-Content "$env:LOCALAPPDATA\ShutdownPilot\state.json"
```

实测要点：设置 1 分钟倒计时后应立刻出现系统关机提示框、托盘图标显示「1」；
点【取消关机】后提示框消失、状态区回到「未设置关机计划」；
退出程序再打开，剩余时间应能正确还原。

## 技术备注（踩过的坑）

- **`/t` 大于 0 隐含 `/f`**：最需要提前知道的一条，直接关系到用户数据安全
- **`shutdown /a` 的退出码 `1116`**（`ERROR_NO_SHUTDOWN_IN_PROGRESS`）表示「本来就没有
  待执行的关机」，必须按成功处理，否则每次取消都会误报失败
- **net48 默认语言版本是 C# 7.3**：`Nullable=enable` 会直接报
  `CS8630: 无效的 nullable 值: C# 7.3 的"Enable"`，必须显式设 `<LangVersion>`
- **`UseWindowsForms` 会隐式全局引入 `System.Windows.Forms` 和 `System.Drawing`**，
  和 WPF 的 `MessageBox` / `Application` / `Path` 撞名。在 csproj 里用
  `<Using Remove="..." />` 移除，需要的文件自己写显式 `using`
- **枚举不要叫 `ShutdownMode`**：和 `System.Windows.ShutdownMode` 撞名，
  本项目的枚举命名为 `ScheduleMode`
- **`Application.MainWindow` 属性会遮蔽同名的 `MainWindow` 类型**：在 `App` 类里写
  `new MainWindow()` 编译不过，要写成 `new ShutdownPilot.MainWindow()`
- **`NotifyIcon.Text` 上限 63 个字符**，超了抛 `ArgumentException`
- **`Bitmap.GetHicon()` 产生的句柄必须 `DestroyIcon` 释放**：否则托盘图标每次刷新
  都会泄漏一个 GDI 句柄。正确做法是 `Icon.FromHandle` 后 `Clone()` 一份，再立刻销毁句柄
- **`DataContractJsonSerializer` 把 `DateTime` 序列化成 `/Date(1797851974181)/` 这种 WCF 格式**，
  不是 ISO 8601。程序自己读写没问题，但别指望能直接拿 JSON 工具看
- **计划任务名放在根目录**（`ShutdownPilot-DailyShutdown`），不带 `文件夹\` 前缀，
  建子文件夹在某些系统上需要额外权限
- **`schtasks /TR` 的值是「完整命令行」，引号必须同时包住 exe 和它的参数**：

  ```text
  ✅ /TR "C:\Windows\System32\shutdown.exe /s /t 0"
  ❌ /TR "C:\Windows\System32\shutdown.exe" /s /t 0
  ```

  写成下面那种，`/s /t 0` 会被 schtasks 当成它自己的参数，报
  「无效参数/选项 - '0'」且**静默创建失败**（退出码非 0）。本项目的创建功能最初就是这么写错的，
  直到用反射调用真实代码做往返测试才发现
- **不要用 Git Bash 手动验证 schtasks**：MSYS 会把 `/Create` 这类以 `/` 开头的参数
  改写成 `C:/Program Files/Git/Create`，报出和真实情况完全无关的错误，容易误导排查方向
- **`DataContractJsonSerializer` 序列化不了 `DateTime.MinValue`**：它会把本地时间按当前时区
  转 UTC，UTC+8 下 `0001-01-01 00:00` 减 8 小时就超出 `DateTime` 下界，抛
  `SerializationException`。本项目曾因此**整个状态文件一次都没写成功过**，而且异常被
  `catch` 吞掉、表面完全正常。表示「还没有」的字段要用 `DateTime?`，不要用 `MinValue`
- **`(int)` 转换超出范围的 `double` 得到的是 `int.MinValue`**（x64 上 `cvttsd2si` 的行为），
  不是异常。把秒数直接 `(int)` 再把负值夹成 0，等于「立即强制关机」。
  范围检查必须在 `double` 上做，转 `int` 之前完成
- **不要在测试中调用 `ApplyCountdown` 传一个「合法边界」的值** —— 它会真的排一个关机任务。
  验证守卫时只传会被拒绝的值（过大/过小），别传刚好通过的那个
- **`System.Drawing.Icon` 读不了 ICO 里的 256px PNG 条目**：请求 256 会返回 128 的图，
  `ToBitmap()` 直接抛 `ArgumentOutOfRangeException`。这是 .NET Framework 上 GDI+ 的限制，
  Explorer 和 WPF 的解码器都正常。本程序不在运行时加载 `app.ico`（托盘图标是动态绘制的），
  所以不受影响；但如果哪天要 `new Icon("app.ico", 256, 256)`，会踩到
- **PowerShell 5.1 按 GBK 读无 BOM 的 UTF-8 脚本**：中文注释的乱码字节可能吞掉换行，
  使下一行代码被当注释跳过。生成图标用的维护脚本请用纯 ASCII 注释
- **NotifyIcon 的释放顺序是硬性的**：必须先 `Visible = false`、再 `Dispose()`，**最后**才能
  释放传给它的 `Icon` 对象。因为 `NotifyIcon` 在 `Visible` 的 setter 和 `Dispose()` 内部
  都会去读 `Icon.Handle`，先释放图标就会抛
  `ObjectDisposedException: 无法访问已释放的对象，对象名: "Icon"`。
  换 `Icon` 时同理：先把新图标赋给 `NotifyIcon.Icon`，再释放旧的
- **开机自启功能已移除**：早期版本会把本程序写进 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`，
  用过的机器升级后可以这样清掉：`reg delete "HKCU\Software\Microsoft\Windows\CurrentVersion\Run" /v ShutdownPilot /f`。
  旧的状态文件里的 `AutoStart` 字段会被反序列化器忽略，不需要手动处理
- **`schtasks /Create` 的命令行参数设不了「到点唤醒」和电池选项**：`WakeToRun`、`DisallowStartIfOnBatteries`
  都没有对应开关，所以每日任务改为生成 XML 再用 `/Create /XML` 注册（`DailyTaskService.BuildTaskXml`）。
  改用 XML 之前走的是 `/TR` 命令行，那时 `/c` 自带的引号必须转义成 `\"`，这条经验仍适用于任何往 `/TR`
  里嵌引号的场合；XML 里直接写字面引号即可
- **任务 XML 的 `<Settings>` 子元素顺序不能乱**：任务计划程序按 schema 顺序校验，顺序错了报「格式不正确」。
  最稳的做法是导出一份系统自己的任务 XML 照着排。本项目只写非默认的四项，顺序为
  `DisallowStartIfOnBatteries` → `StopIfGoingOnBatteries` → `MultipleInstancesPolicy` → `WakeToRun`
- **`StartWhenAvailable` 必须保持 false**：它让错过的触发「尽快补跑」，而本任务的执行效果是关机 ——
  补跑等于用户一开机就被告知 5 分钟后关机
- **测试 `DailyTaskService.Create` / `CreateWeekly` 不要动真实任务**：两者都有按任务名的重载，
  可以用反射加载编译后的 exe 调用 `Create(string, int, int)` 或 `CreateWeekly(string, DayOfWeek, int, int)`
  传临时任务名，查完删掉，真实任务不受影响
- **计划任务的提前量按一天取模**：目标 00:03 → 触发 23:58。「每天 23:58」和「每天 00:03 提前 5 分钟」
  是同一件事，不需要动日期
- **但每周模式凌晨回绕必须移星期**：「周一 00:03 提前 5 分钟」的触发是**周日 23:58**，
  XML 的 `<DaysOfWeek>` 要写 Sunday 而不是 Monday，否则关机会落在周二凌晨。
  规则收敛在 `DailyTaskService.GetTriggerDayOfWeek`，XML 生成和提示文案共用
- **`ScheduleByWeek` / `DaysOfWeek` 内部是 xs:all，子元素顺序不敏感**：和 `<Settings>`（xs:sequence，
  顺序错了报「格式不正确」）不同。星期元素名是英文 Sunday..Saturday，与系统区域无关
- **任务名保持 `ShutdownPilot-DailyShutdown` 不变**：每日/每周共用这一条任务（`/Create /F` 同名覆盖），
  名字里的 Daily 是历史原因；改名会让升级前创建的任务变成孤儿
- **DataContractJsonSerializer 反序列化不执行属性初始化器**：旧状态文件缺 `WeeklyDay` 时得到的是
  0（周日）而不是代码里写的默认周五，要用 `[OnDeserializing]` 回调补默认值；它也不校验枚举范围，
  越界值会静默转成枚举，读取后要归一化（`StateStore.Load`）
- **用 PowerShell 捕获 `schtasks` 输出要显式指定 GBK**：重定向时它按系统 ANSI 代码页输出，
  和 `[Console]::OutputEncoding` 设成什么无关。不指定 `StandardOutputEncoding = GetEncoding(936)`
  的话，中文会变成乱码，看起来像是参数传坏了，实际只是解码错了
- **非提权进程注册 S4U / HighestAvailable 会「拒绝访问」**：实测管理员账户的非提权令牌下，
  「不管用户是否登录都要运行」（S4U）和「使用最高权限运行」哪怕只改一项，`schtasks /Create /XML`
  都被拒绝；两项一起改也一样。所以 `app.manifest` 声明 `requireAdministrator`，启动时提权一次，
  注册 / 删除 / 查询就都在提权上下文里。任务 XML 用 `S4U` 而不是 `Password`，
  避免把用户密码存进任务凭据（改密码后任务会静默失败）；S4U 的代价是「只能访问本地资源」，
  关机是本地操作，不受影响
