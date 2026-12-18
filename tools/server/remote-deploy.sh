#!/usr/bin/env bash
# 在云服务器上执行（由 tools/deploy-server.ps1 上传并调用，不要手动改服务器上的副本）。
# 用法：remote-deploy.sh <根目录> <版本号>
#   <根目录>/releases/<版本号>.tar.gz 已经上传好，里面是 Dockerfile + app/
# 每次部署都会检查初始化（swap、目录、权限），所以第一次部署和以后的部署是同一个流程。
set -euo pipefail
ROOT="$1"
TAG="$2"
NAME=dicetycoon
IMAGE=dicetycoon-server
PORT=5294
APP_UID=1654   # 官方 .NET 镜像里的 app 用户

# ---------- 初始化（幂等） ----------
if [ "$(swapon --show | wc -l)" -eq 0 ]; then
    echo "== 创建 2G swap =="
    if [ ! -f /swapfile ]; then
        fallocate -l 2G /swapfile || dd if=/dev/zero of=/swapfile bs=1M count=2048
        chmod 600 /swapfile
        mkswap /swapfile >/dev/null
    fi
    swapon /swapfile
    grep -q '^/swapfile ' /etc/fstab || echo '/swapfile none swap sw 0 0' >> /etc/fstab
fi
mkdir -p "$ROOT/data" "$ROOT/logs" "$ROOT/hotupdate" "$ROOT/releases"
chown -R "$APP_UID:$APP_UID" "$ROOT/data" "$ROOT/logs"
chmod -R a+rX "$ROOT/hotupdate"

# ---------- 构建镜像 ----------
echo "== 构建镜像 $IMAGE:$TAG =="
WORK="$ROOT/releases/$TAG"
rm -rf "$WORK"
mkdir -p "$WORK"
tar -xzf "$ROOT/releases/$TAG.tar.gz" -C "$WORK"
docker build -q -t "$IMAGE:$TAG" "$WORK" >/dev/null

# ---------- 替换容器 ----------
echo "== 启动新容器 =="
docker rm -f "$NAME" >/dev/null 2>&1 || true
docker run -d --name "$NAME" \
    --restart unless-stopped \
    -p "$PORT:5294" \
    -v "$ROOT/data:/data" \
    -v "$ROOT/logs:/logs" \
    -v "$ROOT/hotupdate:/hotupdate:ro" \
    --memory 700m \
    --log-opt max-size=10m --log-opt max-file=3 \
    "$IMAGE:$TAG" >/dev/null

# ---------- 健康检查 ----------
for i in $(seq 1 30); do
    if curl -fsS "http://127.0.0.1:$PORT/" >/dev/null 2>&1; then
        echo "== 服务已启动：$(curl -fsS "http://127.0.0.1:$PORT/") =="
        break
    fi
    if [ "$i" -eq 30 ]; then
        echo "!! 30 秒内没有启动，最近的日志：" >&2
        docker logs --tail 50 "$NAME" >&2 || true
        exit 1
    fi
    sleep 1
done

# ---------- 清理：只保留最近 3 个版本 ----------
ls -1t "$ROOT/releases" | grep '\.tar\.gz$' | tail -n +4 | while read -r f; do
    rm -rf "$ROOT/releases/$f" "$ROOT/releases/${f%.tar.gz}"
done
docker images "$IMAGE" --format '{{.Tag}}' | sort -r | tail -n +4 | while read -r t; do
    docker rmi "$IMAGE:$t" >/dev/null 2>&1 || true
done
echo "== 部署完成 $TAG =="
