# 发布指南（维护者用）

> 这个文件是给自己留的操作笔记，不需要出现在 Release 说明里。

## 0. 前置

- 已装 Git（本机 `D:\Git\cmd\git.exe`，2.33）
- 有 GitHub 账号
- 仓库已经在本地初始化并且提交过（`git log` 能看到 commit）

## 1. 推送前先改掉占位信息

```bat
cd C:\Users\Lenovo\Documents\deepseek-harness\default-workspace\ets2-adaptive-beam

:: 1) 编辑 LICENSE，把 <你的名字 / Your Name> 改成你的名字或 ID

:: 2) 设置提交身份（只对这个仓库生效，不动全局）
git config user.name "你的名字"
git config user.email "你的邮箱"

:: 3) 让之前那次提交也用你的身份
git add -A
git commit --amend --reset-author --no-edit
```

## 2. 在 GitHub 上建空仓库

1. 打开 <https://github.com/new>
2. Repository name：`ets2-adaptive-beam`
3. 可见性按需选 Public / Private
4. **不要勾** "Add a README file"、"Add .gitignore"、"Choose a license"（否则会和你本地冲突）
5. Create repository

## 3. 关联并推送

```bat
git branch -M main
git remote add origin https://github.com/<你的用户名>/ets2-adaptive-beam.git
git push -u origin main
```

### 关于密码

GitHub 从 2021 年起 **不接受账号密码** 做 git 推送，需要 Personal Access Token：

1. <https://github.com/settings/tokens> → Generate new token (classic)
2. 勾 `repo` 权限，有效期按需
3. 复制生成的 token（只显示一次）
4. `git push` 弹窗时：
   - Username：你的 GitHub 用户名
   - Password：**粘贴 token**（不是登录密码）

Windows 上第一次输入后会被「凭据管理器」记住，之后不用再输。

## 4. 发 Release

1. 仓库页右侧 **Releases** → **Draft a new release**
2. Tag：`v1.0.0`，Target：`main`
3. Title：`v1.0.0 — 首个可用版本`
4. 说明：把 `CHANGELOG.md` 里 v1.0.0 那段粘进去
5. 附件：上传 `ETS2-AdaptiveBeam-v1.0.0.zip`
6. Publish release

## 5. 之后每次更新

```bat
:: 改代码 / 重新编译
build\build_plugin.bat
build\build_panel.bat

:: 更新 CHANGELOG.md，然后
git add -A
git commit -m "fix: ..."      :: 或用 feat/docs/chore 前缀
git push

:: 发新版本
:: Releases -> Draft a new release -> tag v1.0.1 -> 上传新的 zip
```

## 6. 常见问题

| 现象 | 处理 |
|---|---|
| `remote origin already exists` | `git remote set-url origin <新地址>` |
| `Updates were rejected` | 远端有你本地没有的提交：`git pull --rebase origin main` 再 push |
| 推上去中文乱码 | 确认 `git config core.autocrlf false`，文件本身是 UTF-8 |
| 想改用 SSH | `git remote set-url origin git@github.com:<用户名>/ets2-adaptive-beam.git`，并先配好 SSH key |
| 不想用命令行 | 用 GitHub Desktop：Add local repository → Publish；或 VS Code 的源代码管理面板 |

## 7. 可选：提升仓库质量

- 右上角 **About** 里填 Description 和 Topics：`ets2` `euro-truck-simulator-2` `mod` `plugin` `headlights`
- 加 `.github/ISSUE_TEMPLATE/bug_report.md`，让报问题的人附上 `ETS2AdaptiveBeam.log`
- 想做成「源码仓库 + Release 只放二进制」：`git rm -r --cached plugin panel legacy`，加进 `.gitignore`，把二进制只挂在 Release
- 想自动化编译：加 `.github/workflows/build.yml`（Windows runner + MSBuild/csc）