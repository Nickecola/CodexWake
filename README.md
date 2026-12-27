# Codex 语音唤醒

在 Windows 11 登录并解锁后，对着默认麦克风说一声 **Codex**。程序会用系统中文语音说“我在”，并打开桌面版 Codex 的空白新聊天。你还可以添加一个中文、英文或中英混合的唤醒词。之后在新聊天里输入问题，或使用应用自己的语音功能。唤醒程序不会把后续谈话发给 Codex。

## 快速开始

需要 Windows 11 x64、已安装的 Codex 桌面应用、默认麦克风和 Windows 本地中文语音。下载并解压仓库，或在 PowerShell 中执行下列命令。

```powershell
git clone https://github.com/Nickecola/CodexWake.git
Set-Location CodexWake
.\install.ps1 -AutoStart
```

首次安装会联网下载模型、词典和依赖，核对 SHA-256 后在本地编译。使用系统自带的 .NET Framework，无需 Python、云端语音服务或 API 密钥。如果只想手动启动，首次安装时去掉 `-AutoStart` 参数。更新时会保留已有的登录启动设置。

## 设置和试喊

1. 右键任务栏右下角的绿色声波图标，打开 **自定义唤醒词与试喊**。程序已运行时，从开始菜单再次打开“Codex 语音唤醒”也能进入设置。
2. 输入一个词，例如“小助手”“你好小智”或“Hello Computer”。支持常见汉字和英文词典收录的单词，建议用 3 至 6 个汉字。多音字和罕见人名可能读不准。
3. 点 **试喊**，观察音量条和识别次数。窗口打开时，说出唤醒词只会显示结果，方便反复调试。无需填写新词就能试喊 Codex。
4. 点 **保存** 立即生效。**取消** 或关闭窗口将放弃试用中的更改。点 **清空** 再保存即可移除额外的词，保留 Codex。

### 英语 Codex 经常漏听时

打开 **自定义唤醒词与试喊**，点 **学习我的读法**。在接下来的 3 秒内，用平常的语速说一次 Codex，读清结尾的 ks 音。看到“已学到读法”后直接试喊。可以重复几次，程序保留最近 3 种不同的读法。点 **保存** 后生效，想删除时点 **重置读法** 再保存。

这项功能记录发音中的音素顺序，不做身份验证。学习时请避开背景对话，系统会拒绝静音或与 Codex 差别过大的读音。模型可能漏听，也可能把发音相近的词当成唤醒词。

## 日常使用

- 如果找不到图标，请检查向上箭头的折叠菜单。
- **暂停监听**会释放麦克风，选择**恢复监听**可重新启用。锁屏、睡眠时会暂停，解锁或唤醒后恢复。电脑处于睡眠或关机状态时无法语音唤醒。
- **测试回应并新建聊天**用来单独检查扬声器和应用启动。如果这项能用但喊话没反应，请确认 Windows 默认输入设备和麦克风权限，或勾选**提高灵敏度**。
- **登录时启动**控制当前用户的启动文件夹快捷方式。**退出**会停止本次运行。想长期停用，请先取消勾选登录时启动，再退出。手动启动可在开始菜单搜索“Codex 语音唤醒”。

唤醒后有 4 秒冷却时间。程序不验证说话人，其他人、视频中的声音和相近读音（例如英文 codec）也可能触发。

## 本地处理

麦克风数据只在内存中用于匹配唤醒词。程序不保存录音、不转写对话、不上传音频。回应由 Windows 本地语音合成。唤醒时使用固定链接 `codex://threads/new?mode=codex` 打开正式版，链接不包含语音、提示词或项目路径。

- 安装目录为 `%LOCALAPPDATA%\Programs\CodexWake`，独立于这个源码目录。
- `%LOCALAPPDATA%\CodexWake\wake-phrase.txt` 以纯文本形式保存你设置的词。默认留空，不会生成此文件。
- `%LOCALAPPDATA%\CodexWake\codex-phones.txt` 只保存你主动学习并确认的音素序列，不含原始音频。自定义词和读法均保存在本机，卸载时保留。可以在卸载前通过设置清空。
- `%LOCALAPPDATA%\CodexWake\status.log` 记录时间、运行状态、触发和错误。日志超过 64 KiB 后重新写入。此目录也保存灵敏度偏好。

## 构建和维护

在本目录打开 64 位 Windows PowerShell 或 PowerShell 7。构建依赖会缓存在 `build` 目录。合成语音测试需要本机有 Microsoft Zira Desktop 和 Microsoft Huihui Desktop。

```powershell
# 构建，结果写入 out
.\build.ps1

# 安装或更新，立即运行并启用当前用户登录启动
.\install.ps1 -AutoStart

# 在内存中用微软 Zira 和慧慧合成测试语音，不会打开聊天
.\out\TestWake.exe

# 验证自定义词、读法学习、静音拒绝、保存、加载和重置
.\out\TestWake.exe --custom

# 检查默认麦克风 3 秒，仅输出缓冲区数量、峰值和触发次数
.\out\TestWake.exe --mic

# 停止程序，移除应用文件和两个快捷方式，保留个人偏好与状态日志
.\install.ps1 -Uninstall
```

内置 Codex 的发音保存在 UTF-8 编码的 `keywords.txt`。修改内置发音后需要重新安装。用户自定义词可在托盘设置中直接修改。

## 依赖

使用 [sherpa-onnx 中英双语关键词识别模型](https://k2-fsa.github.io/sherpa/onnx/kws/pretrained_models/index.html)及其英文发音词典、[sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx)、[NAudio](https://github.com/naudio/NAudio) 和 [pypinyin](https://github.com/mozillazg/python-pinyin) 的汉字与词组数据。构建脚本只从 pypinyin 安装包提取数据和许可证，生成适合该模型的中文发音表。
