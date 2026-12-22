# Docker 部署指南

BlazorBoilerplate 提供开箱即用的容器化部署：`Dockerfile` + `docker-compose.yml`，一条命令即可拉起 API 与 Web 两个容器。

---

## 一、前置条件

| 组件 | 版本要求 | 说明 |
|---|---|---|
| Docker Engine | 20.10+ | Linux 直接安装；Windows/macOS 用 Docker Desktop 或 WSL2 |
| Docker Compose | v2（`docker compose`） | Docker Desktop 自带；Ubuntu 24.04+ 用 `docker-compose-plugin`，22.04 用 `docker-compose-v2` |

### 方案 A：Docker Desktop（Windows / macOS 推荐）

图形界面一键安装，自带 Compose 与 WSL2 后端。

> **C 盘占用提醒**：Docker 的镜像、容器、卷默认存放在 `%LOCALAPPDATA%\Docker\wsl`，随使用不断膨胀。
> 需要迁到其他盘：Settings → Resources → Advanced → **Disk image location** → Move to…（需先完全退出 Docker Desktop）。

### 方案 B：WSL2 + Ubuntu + Docker Engine（不装 Docker Desktop）

完全掌控数据位置，适合需要原生 Linux 工具链的场景。WSL 发行版与 Docker 数据都落在你指定的盘符上。

**① 把 Ubuntu 装到指定盘符（不占 C 盘）**

```powershell
# 下载官方 rootfs（340MB，单文件无需解压）
curl.exe -L -o D:\Install\WSL\ubuntu-24.04-rootfs.tar.gz `
  https://cloud-images.ubuntu.com/wsl/releases/24.04/current/ubuntu-noble-wsl-amd64-wsl.rootfs.tar.gz

# 导入：第二个参数就是落盘位置
wsl --import Ubuntu-SITL D:\Install\WSL\SITL D:\Install\WSL\ubuntu-24.04-rootfs.tar.gz --version 2
```

> WSL 2.4.5+ 还支持 `wsl --install -d Ubuntu --location D:\Install\WSL\Ubuntu`，
> 已安装的发行版可用 `wsl --manage <名称> --move "<新路径>"` 迁移。

> 本机已备好一键脚本：`D:\Install\WSL\dev\scripts\01-wsl-import.ps1`（校验 + 导入 + 建用户）、
> `02-docker-install.sh`（换源 + 装 Docker Engine）、`03-deploy-project.sh`（同步源码 + compose 构建启动）、
> `04-migrate.ps1`（换电脑时导出/导入发行版）。详见 `D:\Install\WSL\dev\README.md`。

`wsl --import` 不会自动创建普通用户，需要手工补（官方 WSL rootfs **已自带 `[boot] systemd=true`**，systemd 开箱可用）：

```bash
# 在 WSL 内执行
adduser user && usermod -aG sudo user
printf '[user]\ndefault=user\n' > /etc/wsl.conf
```

```powershell
wsl --shutdown   # Windows 侧执行，让配置生效
```

> 若改用 Microsoft Store 版 appx 里的 `install.tar.gz`（而非官方 rootfs），则需自行在
> `/etc/wsl.conf` 补 `[boot] systemd=true` —— 缺了它 `systemctl` 不可用，Docker 服务无法启动。

**② 换国内 apt 源（可选，但强烈建议）**

Ubuntu 24.04 使用 deb822 格式的 `/etc/apt/sources.list.d/ubuntu.sources`（不再是老式的 `sources.list`）：

```bash
sudo sed -i 's@http://archive.ubuntu.com/ubuntu/@https://mirrors.aliyun.com/ubuntu/@g; s@http://security.ubuntu.com/ubuntu/@https://mirrors.aliyun.com/ubuntu/@g' \
  /etc/apt/sources.list.d/ubuntu.sources
sudo apt update
```

**③ 安装 Docker Engine**

```bash
sudo apt update
sudo apt install -y ca-certificates curl
sudo install -m 0755 -d /etc/apt/keyrings
sudo curl -fsSL https://download.docker.com/linux/ubuntu/gpg -o /etc/apt/keyrings/docker.asc
sudo chmod a+r /etc/apt/keyrings/docker.asc

sudo tee /etc/apt/sources.list.d/docker.sources >/dev/null <<EOF
Types: deb
URIs: https://download.docker.com/linux/ubuntu
Suites: $(. /etc/os-release && echo "${UBUNTU_CODENAME:-$VERSION_CODENAME}")
Components: stable
Architectures: $(dpkg --print-architecture)
Signed-By: /etc/apt/keyrings/docker.asc
EOF

sudo apt update
sudo apt install -y docker-ce docker-ce-cli containerd.io docker-buildx-plugin docker-compose-plugin
sudo systemctl enable --now docker
sudo usermod -aG docker $USER      # 免 sudo 使用 docker
```

> 退出并重新登录 WSL 后生效：`exit` → `wsl -d Ubuntu-SITL`。
> Docker 数据默认在 `/var/lib/docker`，位于 ext4.vhdx 内 —— 也就是你指定的 D 盘目录。

**④ ⚠️ 关键：构建时不要在 `/mnt/e` 路径下做**

WSL2 访问 Windows 盘（`/mnt/c`、`/mnt/e`）走 9P 协议，小文件读写极慢。
本项目构建上下文有数千个源文件，直接在 `/mnt/e/...` 下 `docker compose build` 会慢到难以忍受。

```bash
# 在 WSL 内把源码复制到 ext4 文件系统里再构建
mkdir -p ~/src && cd ~/src
cp -r /mnt/e/ELing/Blazor/blazorboilerplate ./blazorboilerplate
cd blazorboilerplate
docker compose up -d --build
```

> 源码改动后的同步：
> `rsync -a --delete --exclude bin --exclude obj --exclude .git /mnt/e/ELing/Blazor/blazorboilerplate/ ~/src/blazorboilerplate/`
> 若只想快速看效果，也可以改用 Docker Desktop（其文件共享有专门优化，不受此限制）。

### 验证

```bash
docker --version
docker compose version
docker run hello-world
```

> 本项目镜像基于 `mcr.microsoft.com/dotnet/sdk:10.0` 与 `mcr.microsoft.com/dotnet/aspnet:10.0`，首次构建需要拉取 .NET 基础镜像（约 700MB）并还原 NuGet 包，请预留 10～20 分钟。

---

## 二、快速开始

```bash
# 1. 构建镜像并后台启动
docker compose up -d --build

# 2. 查看启动日志
docker compose logs -f web

# 3. 浏览器访问
#    http://localhost:5200
```

首次访问会进入**首装向导**（`/setup`）：设置管理员邮箱与密码、选择数据库（SQLite 默认）。完成后所有模块自动激活，无需重启。

### 停止与清理

```bash
docker compose down          # 停止容器，保留数据卷
docker compose down -v       # 停止并删除数据卷（数据库与上传文件一并清除）
docker compose up -d         # 再次启动（数据仍在）
```

---

## 三、容器架构

```
                    ┌───────────────────────────────────────────┐
  浏览器  ────────► │  bb-web  (BlazorBoilerplate.Host.Web)     │
   :5200            │  容器内 :5200   BFF 反向代理 + Blazor UI  │
                    └───────────────┬───────────────────────────┘
                                    │ 容器内网 http://api:5100
                                    │ （注入 Bearer / Cookie 票据）
                    ┌───────────────▼───────────────────────────┐
                    │  bb-api  (BlazorBoilerplate.Host.Api)      │
                    │  容器内 :5100   MVC + OData + 模块运行时   │
                    │  13 个模块热加载（ALC 隔离）              │
                    └───────────────┬───────────────────────────┘
                                    │
                    ┌───────────────▼───────────────────────────┐
                    │  卷 blazorboilerplate-data  →  /data      │
                    │  identity.db / tasks.db / ... （多库）    │
                    │  setup.json（首装状态）                   │
                    │  auth.key（JWT 签名密钥）                 │
                    │  files/（本地上传文件与头像）             │
                    └───────────────────────────────────────────┘
```

**要点：**

- **单镜像双角色**——`api` 与 `web` 使用同一个镜像，由入口脚本参数决定启动哪个宿主，避免重复构建。
- **API 端口默认只绑定 `127.0.0.1`**——外部流量统一走 Web 的 BFF 代理，浏览器与 SignalR 都同源，无需暴露 CORS。
- **模块不进镜像的 publish 产物**——模块是运行时动态加载的，镜像构建阶段用 `scripts/build-module.sh` 打包到 `/app/modules/installed`。

---

## 四、配置项（环境变量）

.NET 原生支持用双下划线 `__` 映射配置层级，以下变量已在 `docker-compose.yml` 中预设：

| 环境变量 | 作用 | 默认值 |
|---|---|---|
| `ASPNETCORE_URLS` | 监听地址 | api `:5100` / web `:5200` |
| `ASPNETCORE_ENVIRONMENT` | 运行环境 | `Production` |
| `BlazorBoilerplate__DataDirectory` | 平台数据目录（数据库/密钥/上传文件） | `/data` |
| `ModuleRuntime__PackagesRoot` | 模块安装根目录 | `/app/modules/installed` |
| `Api__BaseUrl` | **仅 Web**：后端 API 地址 | `http://api:5100` |
| `OPS_HEADLAMP_URL` | **仅 Web**：集群拓扑面板上游地址 | `http://host.docker.internal:8080/` |
| `OPS_CAP_URL` | **仅 Web**：事件总线面板上游地址 | `http://api:5100/` |
| `OPS_ASPIRE_URL` | **仅 Web**：链路追踪面板上游地址 | `http://host.docker.internal:18888/` |
| `TZ` | 容器时区 | `Asia/Shanghai` |

### 生产环境建议追加

```yaml
environment:
  # 反向代理后仍信任 X-Forwarded-* 头（Host.Api 已启用 ForwardedHeaders）
  ASPNETCORE_FORWARDEDHEADERS_ENABLED: "true"
  # 上传体积上限（默认 30MB），按需放宽
  Kestrel__Limits__MaxRequestBodySize: "104857600"
```

### 更换时区

改 `docker-compose.yml` 中的 `TZ` 即可（如 `Europe/London`），镜像已安装 `tzdata`。

### 运维监控面板的同源反向代理

「运维监控」下的集群拓扑 / 事件总线 / 链路追踪三个面板由 Web 宿主通过 **YARP** 同源转发，
浏览器只访问主站地址，面板即使部署在另一台机器也不会因直连地址解析失败而打不开：

| 面板 | 浏览器路径（同源） | 权限点 | 默认上游 |
|---|---|---|---|
| 集群拓扑 Headlamp | `/headlamp/*` | `Platform.Ops.Cluster.Read` | `http://host.docker.internal:8080/` |
| 事件总线 CAP | `/cap/*` | `Platform.Ops.EventBus.Read` | `http://api:5100/` |
| 链路追踪 Aspire | `/aspire/*` | `Platform.Ops.Tracing.Read` | `http://host.docker.internal:18888/` |

**面板和主站不同源（不同机器 / K8s 集群内）时**：只需改对应的 `OPS_*_URL`，
例如把 Headlamp 挪到另一台服务器：

```yaml
environment:
  OPS_HEADLAMP_URL: "http://192.168.1.50:8080/"
  OPS_ASPIRE_URL: "http://aspire.internal:18888/"
```

浏览器侧路径和代码都不用改——请求始终打主站，由 YARP 在服务端转发到任意上游。
若面板在 K8s 集群内，填集群内服务名即可（如 `http://headlamp.headlamp.svc:80/`）。

**权限**：三个路径各自绑定授权策略，未登录返回 401，缺少对应权限返回 403，
与服务端的 `[RequirePermission]`、前端菜单权限语义完全一致（`*` 超级权限同样生效）。
YARP 转发时会移除主站认证 Cookie，不把 `sf_auth` 泄露给上游面板。

**地址配置约束**：「配置地址」只接受 `/` 开头的同源相对路径，不能填 `http(s)://` 外链，
以此保证所有面板访问都经过后端转发和权限校验；历史版本存下的 `*.localhost` 直连地址会自动回退为同源默认路径。
面板在其他机器时改 `OPS_*_URL` 即可，无需改页面地址。

> 技术说明：Aspire Dashboard 官方不支持子路径托管（`<base href="/">` 写死），
> 因此代理层对它额外做了 `<base href>` 与重定向改写，并禁用上游压缩以保证 HTML 改写正确；
> Headlamp 与 CAP 原生支持 `/headlamp`、`/cap` 前缀，直接转发即可。
>
> **CAP Dashboard 启用前提**：事件总线面板仅在 `EventBus:Enabled=true` 且使用 Redis + PostgreSQL 时才由 CAP 挂载，
> 单机 SQLite 模式下 `/cap/*` 会返回 404（属预期，不是代理故障）。

---

## 五、数据持久化与备份

所有可变数据都在具名卷 `blazorboilerplate-data`（挂载点 `/data`）：

```
/data
├── identity.db / tasks.db / files.db / ...   各模块 SQLite 库
├── setup.json                                首装状态（已安装标记）
├── auth.key                                  JWT 签名密钥
└── files/                                    本地上传文件与用户头像
```

**备份**（停机后打包最稳妥）：

```bash
docker compose stop
docker run --rm -v blazorboilerplate-data:/data -v "$PWD":/backup alpine \
    tar czf /backup/platform-data-$(date +%F).tar.gz -C /data .
docker compose start
```

**恢复**：解压回卷后重启容器即可。

> ⚠️ `auth.key` 必须随数据库一起备份。丢失后旧会话的 JWT 将无法校验，用户需重新登录。

---

## 六、常用运维命令

```bash
docker compose ps                      # 查看容器状态与健康检查
docker compose logs -f api             # 跟踪 API 日志（模块加载、调度作业）
docker compose logs --tail=100 web     # 最近 100 行 Web 日志
docker compose restart api             # 重启单个服务
docker compose exec api sh             # 进入 API 容器排查
docker compose down && docker compose up -d --build   # 改代码后重新构建部署
docker image prune -f                  # 清理悬空镜像
```

### 验证部署是否健康

```bash
curl -fsS http://localhost:5100/health/live     # 存活探针（永远 200）
curl -fsS http://localhost:5100/health/ready    # 就绪探针（含数据库与模块检查）
curl -fsS http://localhost:5200/login           # Web 首页（未登录会 302，探针用 login）
```

---

## 七、生产部署建议

1. **前置 Nginx / Traefik 做 TLS 终止**，把 `https://your-domain` 反代到 `127.0.0.1:5200`，并透传 `X-Forwarded-Proto` / `X-Forwarded-For`（Host.Api 已启用 `ForwardedHeaders`）。

   ```nginx
   location / {
       proxy_pass         http://127.0.0.1:5200;
       proxy_set_header   Host              $host;
       proxy_set_header   X-Real-IP         $remote_addr;
       proxy_set_header   X-Forwarded-For   $proxy_add_x_forwarded_for;
       proxy_set_header   X-Forwarded-Proto $scheme;
       # SignalR 长连接
       proxy_http_version 1.1;
       proxy_set_header   Upgrade    $http_upgrade;
       proxy_set_header   Connection "upgrade";
       proxy_read_timeout 600s;
   }
   ```

2. **保留 API 的 `127.0.0.1:5100` 绑定**，不要对公网暴露；所有外部流量统一走 BFF。

3. **数据卷用本地 SSD**（named volume 默认在 `/var/lib/docker/volumes`）。若数据量大，可改为 bind mount 指向专用磁盘：

   ```yaml
   volumes:
     - /srv/blazorboilerplate/data:/data
   ```

4. **备份策略**：SQLite 建议每日停机备份，或用 `sqlite3 .backup` 做热备。

5. **升级流程**：`git pull` → `docker compose up -d --build` → 观察日志确认 13 个模块加载完成。

---

## 八、故障排查

| 现象 | 原因与处理 |
|---|---|
| 启动报 `未找到模块` / 模块列表为空 | `ModuleRuntime__PackagesRoot` 未指向镜像内路径。应为 `/app/modules/installed` |
| 前端页面空白、控制台 404 | 模块前端 DLL 未加载。执行 `docker compose exec api ls /app/modules/installed` 确认 13 个模块目录存在 |
| 登录后刷新即掉线 | `/data/auth.key` 未持久化或卷未挂载。检查 `docker compose exec api ls -l /data/auth.key` |
| 上传头像 404 | 文件存储根目录随数据目录走。确认 `/data/files` 存在且 API 容器对该卷有写权限 |
| API 日志出现 `database is locked` | 确认使用 SQLite 且未把数据目录放在 NFS/网络盘上；SQLite 不支持跨主机共享写入 |
| 构建时 NuGet 还原失败 | 检查网络与代理；`dotnet restore` 已使用缓存挂载，重试即可复用已下载的包 |

---

## 九、不使用 Docker 的本地部署

如需直接跑二进制（例如内网无 Docker 环境）：

```bash
# 打包模块（Windows 用 build-module.ps1，Linux/macOS 用 build-module.sh）
bash scripts/build-module.sh --configuration Release

# 发布两个宿主
dotnet publish src/Hosts/BlazorBoilerplate.Host.Api -c Release -o out/api
dotnet publish src/Hosts/BlazorBoilerplate.Host.Web -c Release -o out/web

# 启动（模块根目录用绝对路径，避免依赖源码树深度）
ModuleRuntime__PackagesRoot=$PWD/modules/installed \
BlazorBoilerplate__DataDirectory=$PWD/data \
ASPNETCORE_URLS=http://+:5100 dotnet out/api/BlazorBoilerplate.Host.Api.dll
```

```bash
Api__BaseUrl=http://localhost:5100 \
ModuleRuntime__PackagesRoot=$PWD/modules/installed \
ASPNETCORE_URLS=http://+:5200 dotnet out/web/BlazorBoilerplate.Host.Web.dll
```

> 注意：把 `modules/installed` 与 `data` 放在**发布目录同级**，或显式指定绝对路径，否则模块与数据库会被写进意外的相对目录。

---

## 十、文件清单

| 文件 | 作用 |
|---|---|
| `Dockerfile` | 多阶段构建：SDK 阶段编译+打包模块，ASP.NET 阶段运行 |
| `docker-compose.yml` | API + Web 双容器编排、数据卷、健康检查 |
| `docker/entrypoint.sh` | 按 `api`/`web` 角色启动对应宿主；Web 启动前等待 API 就绪 |
| `.dockerignore` | 排除构建产物与本地数据，缩小构建上下文 |
| `scripts/build-module.sh` | Linux/macOS 版模块打包（Docker 构建阶段调用） |
| `scripts/build-module.ps1` | Windows 版模块打包（与上者逻辑等价） |
