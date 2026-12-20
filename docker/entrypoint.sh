#!/usr/bin/env bash
# 容器入口：按角色启动 API 或 Web 宿主。
#   api → BlazorBoilerplate.Host.Api（容器内 5100）
#   web → BlazorBoilerplate.Host.Web（容器内 5200，BFF 反向代理到 api:5100）
set -euo pipefail

ROLE="${1:-web}"

case "$ROLE" in
  api)
    echo "[entrypoint] 启动 API 宿主：ASPNETCORE_URLS=${ASPNETCORE_URLS:-http://+:5100}"
    cd /app/api
    exec dotnet BlazorBoilerplate.Host.Api.dll
    ;;
  web)
    api_url="${Api__BaseUrl:-http://api:5100}"
    echo "[entrypoint] 等待 API 就绪：${api_url}"
    for _ in $(seq 1 60); do
      if curl -fsS "${api_url}/health/live" >/dev/null 2>&1; then
        echo "[entrypoint] API 已就绪"
        break
      fi
      sleep 2
    done
    echo "[entrypoint] 启动 Web 宿主：ASPNETCORE_URLS=${ASPNETCORE_URLS:-http://+:5200}"
    cd /app/web
    exec dotnet BlazorBoilerplate.Host.Web.dll
    ;;
  *)
    echo "用法：entrypoint.sh [api|web]" >&2
    exit 1
    ;;
esac
