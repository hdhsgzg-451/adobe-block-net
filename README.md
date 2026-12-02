# Adobe 盗版提示解除器 / Adobe Genuine Blocker

> 按软件单独断开 / 恢复 Adobe 系软件的联网，阻止正版检测弹窗。纯本地防火墙规则，不改动 Adobe 任何文件，随时可逆。

![界面截图](screenshot.png)

## 功能

- **每个软件单独控制**：列表里每个 Adobe 软件一行，最左边是它自己的图标，行尾有「断开 / 恢复」两个按钮
- **状态一目了然**：已断开 / 联网中 / 部分断开（读真实防火墙规则，不是记状态）
- **自动搜索**：按 盘根目录 → `Program Files` → `Program Files (x86)` → 各盘 `software / 软件 / ruanjian / adobe` 的顺序扫描
- **手动添加**：扫不到就自己选安装目录，可以加多个
- **全部断开 / 全部恢复**：一键批量，可选同时屏蔽 Adobe 域名（改 hosts，恢复时自动撤销）
- **覆盖全系全版本**：靠 exe 的「公司 = Adobe」信息和产品名特征识别，不写死版本号
- **可逆**：所有改动都能一键还原，不碰 Adobe 安装目录里的任何文件

## 支持的软件

Photoshop / Illustrator / InDesign / InCopy / Premiere Pro / After Effects / Audition / Acrobat /
Lightroom / Animate / Dreamweaver / Media Encoder / Character Animator / Bridge / Dimension /
Substance / Prelude / FrameMaker / Captivate / RoboHelp 等，任意年份版本。

还会顺带识别 Adobe 的公共后台组件（Adobe Desktop Service、IPCBroker、CCXProcess、CoreSync、
Update Helper、授权助手等），单独列成一行 `[共享组件] Adobe`。

## 使用方法

1. 双击 `Adobe盗版提示解除器.exe`（或自己编译，见下）。需要管理员权限：状态列显示「需管理员」时，点任意按钮会提示以管理员身份重启。
2. 点「① 自动搜索」，等它扫完；扫不全就「添加文件夹…」补。
3. 在要断网的那一行点「断开」；想放开点「恢复」。
4. 想一次性全断：点「全部断开」；想全部还原：点「全部恢复」。

## 原理

对每个识别出来的 exe 建一条 Windows 防火墙**出站阻断**规则：

```
netsh advfirewall firewall add rule name="AdobeBlockNet-<hash>-<文件名>" ^
      dir=out action=block program="<exe 路径>" enable=yes profile=any ^
      remoteip=1.0.0.0-126.255.255.255,128.0.0.0-223.255.255.255
```

几个设计点：

- **规则名按程序路径算 hash**：同一程序不会重复建规则；单独恢复只删它自己的规则，不影响其它软件
- **只挡公网 IPv4，保留 127.0.0.1 回环**：Premiere 与 After Effects 之间的 Dynamic Link、本地 IPC 照常工作
- **不碰 Adobe 文件**：只加防火墙规则（可选改 hosts），卸载就是删规则
- **旧规则自动清理**：发现同名程序的历史规则会先删再建，不会出现「点了恢复却还被挡住」

## 断网后的影响

| 会失效 | 不受影响 |
| --- | --- |
| Adobe Fonts 字体同步、云文档、素材库 | 本地编辑、导出、渲染 |
| 更新检查、Creative Cloud 同步 | 插件、快捷键、工作区配置 |
| 团队项目 / 共享审阅 | Dynamic Link（走本地回环） |

## 从源码编译

只需要 Windows 自带的 .NET Framework 4.x 编译器，不用装 Visual Studio：

```bat
"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe" ^
  /target:winexe /platform:anycpu /optimize+ /codepage:65001 ^
  /win32icon:app.ico /win32manifest:app.manifest ^
  /out:Adobe盗版提示解除器.exe ^
  /reference:System.dll /reference:System.Core.dll ^
  /reference:System.Drawing.dll /reference:System.Windows.Forms.dll ^
  /reference:Microsoft.CSharp.dll ^
  Program.cs
```

`build-icon.ps1` 把一张 PNG 转成多尺寸 `app.ico`（16/24/32/48/64/128/256）。

## 命令行（调试用）

```
程序.exe --scan    <日志>             只扫描，把结果写进日志
程序.exe --status  <日志>             列出当前所有 AdobeBlockNet-* 规则
程序.exe --block   <日志> <列表文件>   按列表里的 exe 路径断开（需管理员）
程序.exe --unblock <日志> <列表文件>   只恢复列表里的 exe（需管理员）
程序.exe --restore <日志>             删除本工具建立的全部规则并撤销 hosts（需管理员）
```

## 常见问题

- **状态列写着「需管理员」**：右键 →「以管理员身份运行」。
- **列表是空的**：用「添加文件夹…」手动指定 Adobe 安装目录。
- **想单独放行某个程序**：找到它那一行点「恢复」。
- **换电脑**：整个文件夹拷过去就能用，免安装。

## 免责声明

本工具只修改本机的 Windows 防火墙出站规则（以及可选的 hosts），不修改、不破解、不绕过任何
Adobe 软件本身的授权校验，也不包含任何 Adobe 代码或密钥。请在你**合法持有授权**的软件与设备上
使用；是否使用、如何使用由使用者自行决定并承担相应责任。

## License

[MIT](LICENSE)
