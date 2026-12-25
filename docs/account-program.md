# 账号程序

登录、好友聊天和云备份由独立程序 `DactAccount.exe` 完成。它不开源，随插件以编译好的文件发布；插件只负责显示界面，通过本机命名管道和它通信。

| 部分 | 位置 | 许可证 |
|---|---|---|
| 账号程序 | `vendor/DactAccount/` 里的压缩包 | 专有，见同目录 `LICENSE.txt` |
| 管道消息格式 | `src/DalamudActCompat/Account/Protocol/` | MIT，两边使用同样的文件 |
| 插件一侧的启动、监督和界面 | `src/DalamudActCompat/Account/`、`UI/` | GPL-3.0 |

## 分工

- 账号程序保存登录状态、连接服务器、加密和解密备份。登录令牌、恢复密钥和服务器接口不经过插件。例外：用户输入的密码，以及注册后要用户抄下的恢复密钥，会经过界面。
- 插件读写本机配置：打包、预览和覆盖。交给账号程序的配置包没有加密，所以只放在临时目录，用完立即删除。
- 不登录就不能使用 DACT，这条判断在插件里，依据是账号程序报告的状态。

## 运行

- 插件核对 `account.lock.json` 里的校验值，把程序解压到 `%LOCALAPPDATA%\DalamudActCompat\Account\<校验值前 16 位>\` 后启动。不放在插件目录或配置目录，是因为运行中的程序会锁住所在目录，影响更新和恢复出厂设置。
- 每个请求使用一条新的管道连接；`watch` 连接一直保持，用来接收状态。插件发送前核对管道另一端的进程号。
- 程序意外退出或 15 秒没有响应时自动重启，间隔 1、2、5、30 秒；连续 4 次启动后都没有响应就停下，等用户点“重试”。之前已登录的，DACT 最多继续工作 5 分钟；封禁没有这个宽限。
- 游戏退出或插件卸载后，账号程序会自己退出。

## 只认官方插件

- 从支持签名核对的版本开始，发布版账号程序只接受官方签过名的 `DalamudActCompat.dll`。自己编译的插件其他功能照常，但不能使用账号。
- 发布流程用 Actions 密钥 `DACT_PLUGIN_SIGNING_KEY` 签名，签名放在 `account/plugin.sig`。`collect-release.ps1` 会用 `account.lock.json` 里的 `pluginPublicKey` 核对，没有签名或签名不对就停止发布。
- `account.lock.json` 没有 `pluginPublicKey`，说明随包的账号程序还不核对签名。

## 更新账号程序

替换 `vendor/DactAccount/` 里的压缩包，并更新 `account.lock.json` 的两个校验值；程序核对签名时，`pluginPublicKey` 填编译它用的公钥（PEM 文本）。`Account/Protocol/` 必须和编译该程序时的文件一致；有不兼容的改动时提高 `AccountProtocol.Version`。
`PackageSmokeTests --account-program-only` 会用随包的程序和一个模拟程序测试上面这些行为。
