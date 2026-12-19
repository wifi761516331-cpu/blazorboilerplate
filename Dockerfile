# syntax=docker/dockerfile:1.7
# ---------------------------------------------------------------------------
# BlazorBoilerplate 容器镜像
#
# 单镜像双角色：同一镜像通过 entrypoint 参数分别以 API（5100）或 Web（5200）启动，
# 由 docker-compose.yml 编排为两个容器（见文件末尾说明）。
#
# 构建：docker compose build        （等价 docker build -t blazorboilerplate:local .）
# 运行：docker compose up -d
# ---------------------------------------------------------------------------

ARG SDK_IMAGE=mcr.microsoft.com/dotnet/sdk:10.0
ARG ASPNET_IMAGE=mcr.microsoft.com/dotnet/aspnet:10.0

# ============================== 构建阶段 ==============================
FROM ${SDK_IMAGE} AS build
WORKDIR /src

ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1 \
    DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1

# 先只拷构建配置与源码，利用 Docker 层缓存避免依赖还原被反复触发
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/ src/
COPY scripts/ scripts/

# NuGet 包缓存挂载（宿主机持久，重复构建不再联网下载）
RUN --mount=type=cache,target=/root/.nuget/packages,sharing=locked \
    dotnet restore src/Hosts/BlazorBoilerplate.Host.Api/BlazorBoilerplate.Host.Api.csproj \
 && dotnet restore src/Hosts/BlazorBoilerplate.Host.Web/BlazorBoilerplate.Host.Web.csproj

# 发布两个宿主（Web 含 Blazor WebAssembly 客户端静态资源）
RUN --mount=type=cache,target=/root/.nuget/packages,sharing=locked \
    dotnet publish src/Hosts/BlazorBoilerplate.Host.Api/BlazorBoilerplate.Host.Api.csproj \
        -c Release --no-restore -o /out/api \
 && dotnet publish src/Hosts/BlazorBoilerplate.Host.Web/BlazorBoilerplate.Host.Web.csproj \
        -c Release --no-restore -o /out/web

# 打包模块（运行时动态加载，publish 不会带上；产物落在 modules/installed/{id}/{version}）
# sed 去 CRLF：Windows 检出的脚本带 \r 会让 bash 报 "command not found"
RUN --mount=type=cache,target=/root/.nuget/packages,sharing=locked \
    sed -i 's/\r$//' scripts/build-module.sh \
 && bash scripts/build-module.sh --configuration Release

# ============================== 运行阶段 ==============================
FROM ${ASPNET_IMAGE} AS runtime

# curl：compose 健康检查探针；tzdata：容器时区（TZ 环境变量）
RUN apt-get update \
 && apt-get install -y --no-install-recommends curl tzdata \
 && rm -rf /var/lib/apt/lists/*

ENV DOTNET_RUNNING_IN_CONTAINER=true \
    DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1 \
    TZ=Asia/Shanghai

WORKDIR /app

# 数据目录（SQLite 库 / setup.json / auth.key / 上传文件）与模块目录
RUN mkdir -p /app/api /app/web /app/modules/installed /data \
 && chown -R app:app /app /data

COPY --from=build --chown=app:app /out/api /app/api
COPY --from=build --chown=app:app /out/web /app/web
COPY --from=build --chown=app:app /src/modules/installed /app/modules/installed
COPY --chown=app:app docker/entrypoint.sh /usr/local/bin/entrypoint.sh
RUN chmod +x /usr/local/bin/entrypoint.sh \
 && sed -i 's/\r$//' /usr/local/bin/entrypoint.sh

USER app

EXPOSE 5100 5200

ENTRYPOINT ["/usr/local/bin/entrypoint.sh"]
CMD ["web"]
