#!/usr/bin/env bash
# 拉取编译/打包所需的上游二进制（不打进 git）
set -euo pipefail
cd "$(dirname "$0")/.."

RS_VER=1.1.16
API_VER=v2.7
MIRROR="${MIRROR:-}"   # 例：MIRROR=https://gh-proxy.com/https://github.com

mkdir -p vendor/server vendor/api

echo "==> rustdesk-server ${RS_VER}"
curl -L --retry 3 -o vendor/rs-server.zip \
  "${MIRROR}https://github.com/rustdesk/rustdesk-server/releases/download/${RS_VER}/rustdesk-server-windows-x86_64-unsigned.zip"
rm -rf vendor/server && unzip -oq vendor/rs-server.zip -d vendor/server

echo "==> rustdesk-api ${API_VER}（可选，仅 AI 路线需要）"
curl -L --retry 3 -o vendor/rs-api.zip \
  "${MIRROR}https://github.com/lejianwen/rustdesk-api/releases/download/${API_VER}/windows-amd64.zip"
rm -rf vendor/api && unzip -oq vendor/rs-api.zip -d vendor/api

echo "==> 校验"
ls -l vendor/server/x86_64/hbbs.exe vendor/server/x86_64/hbbr.exe vendor/server/x86_64/rustdesk-utils.exe
