# 部署到云服务器

游戏服务器跑在云服务器的 Docker 容器里，热更新文件也由它提供（`/hotupdate/`，见 [HotUpdate.md](HotUpdate.md)）。

## 当前环境
| 项 | 值 |
|---|---|
| 云服务器 | 阿里云轻量应用服务器（华东 2 上海），2 核 1G，Alibaba Cloud Linux 3，自带 Docker |
| 防火墙 | 阿里云控制台放行 TCP 22（ssh）、5294（游戏 + 热更新） |
| 客户端连接地址 | `ws://139.224.169.126:5294/ws`，真机默认就是它（`HotUpdateInfo.DefaultServerUrl`，从安装包 1.1 起）；热更新地址由它自动推导 |
| 服务器目录 | `/srv/dicetycoon/` |

服务器目录：
```
/srv/dicetycoon/
  data/        SQLite 数据库（dicetycoon.db）—— 重要，定期备份
  logs/        服务器日志（按天滚动，保留 14 天）
  hotupdate/   热更新文件（publish-hotupdate.ps1 写入）
  releases/    最近 3 次部署的包
  remote-deploy.sh
```
容器名 `dicetycoon`，镜像 `dicetycoon-server:<版本号>`。容器设为 `--restart unless-stopped`，服务器重启后自动运行，内存上限 700MB；服务器上有 2G swap。

## 每台电脑的准备（一次）
1. 配置 ssh 免密登录（需要服务器密码，在阿里云控制台“设置密码”）：
   ```powershell
   # 没有密钥时先生成：ssh-keygen（一路回车）
   type $env:USERPROFILE\.ssh\id_rsa.pub | ssh root@<IP> "mkdir -p ~/.ssh && cat >> ~/.ssh/authorized_keys && chmod 700 ~/.ssh && chmod 600 ~/.ssh/authorized_keys"
   ```
2. 创建 `tools\deploy.local.json`（不进 git）：
   ```json
   {
     "sshHost": "root@<IP>",
     "remoteRoot": "/srv/dicetycoon"
   }
   ```
3. 出热更新包还需要装 Unity 和 HybridCLR。新电脑的完整准备步骤见 [UpdateGuide.md](UpdateGuide.md) §1。

## 部署服务器
```bat
powershell -ExecutionPolicy Bypass -File tools\deploy-server.ps1
```
流程：
1. `dotnet test`，失败就停止；加 `-SkipTests` 跳过。
2. `dotnet publish`（linux-x64，依赖框架）。
3. 打包，上传到 `releases/`。
4. 在服务器上执行 `remote-deploy.sh`：初始化（swap、目录、权限，已做过就跳过）→ `docker build` → 替换容器 → 健康检查（30 秒内 `/` 返回正常）→ 清理旧版本。

正在进行的对局会中断，尽量在没人玩时部署。第一次部署会自动建库。现在还没有数据库迁移，**改表结构前先备份**，再删除 `data/dicetycoon.db`。

## 发布热更新到云服务器
```bat
powershell -ExecutionPolicy Bypass -File tools\publish-hotupdate.ps1 -Cloud
```
改了 Shared 或配表时，发布完热更新**立即**部署服务器（HotUpdate.md §5）。

## 日常流程速查
| 改了什么 | 要做的 |
|---|---|
| 客户端代码 / 界面 / 美术 / 音效 | Unity：Tools/HotUpdate/Build Hot Update → `publish-hotupdate.ps1 -Cloud` |
| Shared 规则 / 协议 / 配表 | （客户端受影响时 `ProtocolInfo.Version` +1）→ 打热更新包 → `publish-hotupdate.ps1 -Cloud` → `deploy-server.ps1` |
| 只改服务器 | `deploy-server.ps1` |
| 启动器 / 第三方包 / Unity 设置 | 提高 bundleVersion → 打整包 → `publish-hotupdate.ps1 -Cloud` → 发 APK |

## 运维
```bash
ssh root@<IP>
docker ps                                   # 容器状态
docker logs --tail 100 dicetycoon           # 控制台日志
tail -f /srv/dicetycoon/logs/server-*.log   # 文件日志
docker restart dicetycoon                   # 重启
curl http://127.0.0.1:5294/                 # 在线人数、房间数
```

**回滚到上一个版本**（最近 3 个镜像都保留着）：
```bash
docker images dicetycoon-server             # 找到上一个版本号
docker rm -f dicetycoon
docker run -d --name dicetycoon --restart unless-stopped -p 5294:5294 \
  -v /srv/dicetycoon/data:/data -v /srv/dicetycoon/logs:/logs -v /srv/dicetycoon/hotupdate:/hotupdate:ro \
  --memory 700m --log-opt max-size=10m --log-opt max-file=3 dicetycoon-server:<上一个版本号>
```

**备份数据库**（在本机执行）：
```powershell
scp root@<IP>:/srv/dicetycoon/data/dicetycoon.db .\backup-$(Get-Date -Format yyyyMMdd).db
```
阿里云控制台也可以创建快照（免费 3 个），大改动前建议先拍一个。

## 以后
- 正式上线要绑域名、启用 wss/https，大陆服务器需要先做 ICP 备案；到时在前面加一层 Nginx 或 Caddy 做 TLS 终止。
- 热更新文件多了以后可以改用 OSS + CDN（HotUpdate.md §6）。
