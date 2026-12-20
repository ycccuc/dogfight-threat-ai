# Mirror 独立服与房间权限

Mirror 独立服负责大厅、自由对战和合作清剿的会话管理。房主权限独立于 Host 本地连接，支持房主移交和空房复用。

[多房间部署与验收](NGINX联机网关.md#多房间) · [大厅操作](机库大厅.md)

## 运行规则

- 每个逻辑服进程承载一个大厅和一场对局，不支持一个进程中并发多个独立房间。
- 第一名成功生成大厅玩家的成员成为房主，房主离开后按加入顺序移交。
- 房主只拥有房间权限。多房间模式由目录签发一次性凭证，战斗服验证游客会话、协议和目标实例。断线后依据原会话恢复保留席位，不能用 Mirror 连接编号代替身份。
- 本机 Host 与单服直连用于调试，不能验证目录签发、密码房与游客重连。
- 全部参战玩家必须准备且达到最少人数，房主才能请求开局。服务器每次重新检查，客户端按钮只显示服务器下发的状态。
- 对局中拒绝新增参战席位，已保留席位的重连与独立旁观单独处理。已在场成员在服务器切换场景后重新生成玩家。
- 合作清剿和自由对战结束后，结算卡片缩小淡出，战斗服将房间内所有连接切回同一个大厅。
- 独立服所有成员离开后继续监听。空战斗场景会回到大厅，准备状态清空。
- Host 进程退出仍会终止其内嵌的服务器。暂不支持 Host 迁移。

## 会话边界

- 将成员、准备状态和房主规则拆入纯 C# RoomSession。
- 开局与返回大厅改为网络请求，由服务器检查权限。
- 大厅和结算界面读取服务器下发的房主状态。
- 增加独立服启动入口和 Network 程序集。

## 代码职责

| 位置 | 职责 |
|---|---|
| Core/Session/RoomSession | 成员、准备状态、房主顺序与开局基本规则，不引用 Unity 或 Mirror |
| Network/Session/DogfightNetworkManager | 连接生命周期、服务器权限复核、席位、场景切换 |
| Network/Session/SessionMessages | 低频房间请求与服务器下发的界面状态 |
| Network/Session/DedicatedServerBootstrap | 独立服进入大厅与启动入口 |
| Network/Lobby | 大厅输入、准备和按钮表现 |
| Network/Battle | 战斗输入与状态同步，复用现有 Core 模拟 |

Network 已单独使用 DogfightThreatAI.Network 程序集，依赖 Core、Gameplay、UI 和 Mirror。依赖不反向进入 Core。

## 通信流程

SessionRequestMessage 只携带操作类型，发送者身份由 Mirror 连接确定。服务器检查认证阶段、场景加载、玩家对象和房主权限，并限制请求频率。

开局还会检查大厅场景、切场景状态、人数、每个参战席位的准备状态以及战斗配置。返回大厅仅在活动对局已经结束时允许。未知操作不会触发场景变化。

服务器逐连接下发 SessionStateMessage，包括该接收者的房主标记、能否开局、人数与准备数。房主移交在战斗与结算阶段也更新 UI。大厅准备继续通过玩家的有权限 Command 发起，再由会话管理器验证。

飞行输入、NetworkTransform 和战斗插值沿用既有实现。

## 单个战斗服调试

完整联机测试使用[多房间脚本](NGINX联机网关.md#多房间)。以下流程用于隔离检查单个实例。

### 在编辑器测试 server-only

打开 LobbyScene，选择 LobbyNetworkRoot，在 DogfightNetworkManager 中勾选 Server Only In Editor，通过「本次从当前场景运行」进入 Play。此时调用 StartServer，不调用 StartHost，没有本地玩家飞机。取消勾选即可恢复普通交互启动。

普通客户端在连接设置中选择「直连服务器」。“本机建房（测试）”保留原 Host 启动方式，只用于开发调试。独立服的房主由进入顺序决定，不需要在客户端启动服务器。

客户端和服务端必须使用同一协议版本。旧客户端包缺少新增消息的序列化与处理器，需要重新构建。

### 构建后启动

Unity Dedicated Server 构建会根据 UNITY_SERVER 自动加载大厅并调用 StartServer。普通桌面构建也可以显式使用以下参数作为服务端运行：

```text
Dogfight.exe -batchmode -nographics -dogfightServer -logFile server.log
```

端口沿用 KCP Transport 配置，默认 7777/UDP。仅指定 -batchmode 不会自动开服，需使用 -dogfightServer 或 Dedicated Server 构建。

### 手动验收

1. 独立服启动，两个新版普通客户端连接，服务器没有 localConnection。
2. 两人准备，队员无法开局，房主可分别发起自由对战与合作清剿。
3. 战斗加载、飞行、射击、伤害和结果由服务器推进。
4. 确认结算卡片收起后，双方自动返回原大厅，每个人都需要重新准备。
5. 原房主在大厅、战斗或结算阶段离开，剩余玩家的权限正常更新。
6. 最后一名玩家在战斗中离开，服务器回大厅并继续监听。再进入的玩家成为新房主。

### 合作清剿阵亡观战

飞机被击毁后，相机自动跟随一名存活队友。血量、机炮、推进和空域图跟随被观战的飞机。两名及以上队友存活时，按 Q 或 E 按席位顺序向前或向后切换。当前目标被击毁或离场时，自动切换到下一名存活队友。任务结束后显示结算。

2026-11-28 在 Unity PlayMode 中用一个 Host 和两个本机 KCP 连接验证了切换视角、观战目标阵亡后的自动接替及全员阵亡后的结算。独立服会话和单机关卡回归也通过。

## 接入 NGINX

目录负责分配实例，NGINX 按端口将同一房间的玩家和旁观者转到同一战斗服。多房间实例由脚本指定端口，不能沿用直连的默认值。详见[端口映射](NGINX联机网关.md#请求与端口)与[断线重连](NGINX联机网关.md#断线重连)。

### 参考文档

- https://mirror-networking.gitbook.io/docs/manual/components/network-manager
- https://mirror-networking.gitbook.io/docs/manual/guides/communications/remote-actions
- https://mirror-networking.gitbook.io/docs/manual/guides/communications/networkmanager-callbacks
- https://docs.nginx.com/nginx/admin-guide/load-balancer/tcp-udp-load-balancer/
