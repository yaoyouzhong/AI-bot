# Cloud GitHub 发布身份 / Cloud GitHub release identity

Cloud 的 HTTP secret 与 OIDC 身份别名不同。HTTP secret 向程序提供占位符，真实凭据只由代理在获准的 HTTPS 域名替换；无需读取或重新录入密钥，也无需为已有 ready 绑定寻找 OIDC alias。

先用 Cloud 环境状态确认 `AIBOT_GITHUB_RELEASE_TOKEN` 是当前任务请求且 ready 的 HTTP secret，允许 `api.github.com` 和 `uploads.github.com`。不能把同名普通环境变量当作这种绑定证明。只有保存个人密钥、但环境未请求对应 Key 时，任务不会得到它；若修改的是可复用环境配置，须发布后从新任务验证。当前任务已 ready 时，可直接使用新进程验证，不必仅为该绑定重建任务。

显式选择专用名称；命令中仅出现非敏感名称：

```bash
AIBOT_GITHUB_HTTP_SECRET_NAME=AIBOT_GITHUB_RELEASE_TOKEN \
  python scripts/github_cli.py api user --jq .login
```

发布命令也使用同一选择器运行 `release_pipeline.py`。封装只向 GitHub CLI 子进程的 `GH_TOKEN` 传递平台占位符，保留代理、CA、原绑定及其他保护变量，不修改父进程认证。不选择时沿用原认证；显式选择的绑定缺失或名称不受支持时立即失败，不回退到其他身份。

不要回显、检查格式、持久化或导出占位符，更不能尝试读取真实令牌。禁止调试输出认证头、绕过代理或关闭 TLS 校验。

只读 API 200 仅证明该请求获得有效身份。代理可能为普通 API 自动提供连接身份，因此即使客户端已选择专用占位符，也不能仅凭相同账号/到期时间证明该占位符已被替换。`/user`、仓库 push/admin 信息和允许域名也不证明 Release 上传权限。验证上传须使用另行明确授权的非生产资源，或平台提供的脱敏路由证据；不向正式发布添加测试附件。

For Cloud HTTP secrets, the process receives a placeholder; the proxy supplies the real credential only to allowed HTTPS destinations. This does not require an OIDC alias. Select the configured network binding by name with `AIBOT_GITHUB_HTTP_SECRET_NAME=AIBOT_GITHUB_RELEASE_TOKEN`. Only the CLI child receives the placeholder as `GH_TOKEN`; inherited proxy/trust/guard settings and parent credentials remain intact. Explicit missing or unsupported selections fail without fallback. Never print or persist credential material. A successful REST read does not prove the upload route or distinguish an automatically supplied API identity; use separately authorized nonproduction upload validation or sanitized platform evidence.

依据：[Cloud HTTP secrets](https://learn.chatgpt.com/docs/environments/cloud-environments)、[GitHub CLI 环境变量](https://cli.github.com/manual/gh_help_environment)。
