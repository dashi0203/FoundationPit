# 给 Codex 的同步模板

每次推送更新后，回复结尾原样附上下面这段，放在一个 ```text 代码框里（代码框前注明这次的最新提交号和提交信息）。用户用本地 Codex 把本地工程同步到开发分支；模板只做 fetch / switch / ff-only merge 和核对，不让 Codex 改任何文件。

本地工程目录：`D:\Unity\Project\FoundationPit`（用户确认后改成实际路径）。开发分支：`claude/clever-mendel-pzrqic`。

---

只做下面这几步，不要操作 Unity 界面，不要用 computer use，不要新建、修改、提交或删除任何文件：

项目目录：D:\Unity\Project\FoundationPit

1. 在项目目录运行 git status，把输出原样发给我。
   - 如果被改动（modified）的已跟踪文件只有 .gitignore，或者没有，直接继续。
   - 如果还有别的被改动的已跟踪文件（尤其是 .cs、.asmdef、.md），先停下来告诉我，不要自己还原。
   - 未跟踪的文件一律不要动（Packages、ProjectSettings、Assets/Settings、场景、.meta 等都是本地的）。
2. git fetch origin +refs/heads/claude/clever-mendel-pzrqic:refs/remotes/origin/claude/clever-mendel-pzrqic
3. git switch claude/clever-mendel-pzrqic
   - 如果报 "invalid reference" 或分支不存在，改用（不要加 --track）：
     git switch -c claude/clever-mendel-pzrqic origin/claude/clever-mendel-pzrqic
   - 如果报 "untracked working tree files would be overwritten"，停下来把列出的文件发给我，不要自己删。
   - 如果报 "Your local changes to the following files would be overwritten"，停下来把列出的文件发给我，不要自己还原或 stash。
4. git merge --ff-only origin/claude/clever-mendel-pzrqic
   - 如果报 "Your local changes to the following files would be overwritten"，同样停下来把列出的文件发给我，不要自己还原或 stash。
   - 如果报 "Not possible to fast-forward"，停下来告诉我，不要 merge 或 rebase。
5. 依次运行这三条，把输出都发给我：
   git log -1 --oneline
   git rev-parse --short HEAD
   git rev-parse --short origin/claude/clever-mendel-pzrqic
   后两条输出一样，就说明已经是最新；不一样就停下来告诉我。

做完就结束，不要打开或操作 Unity，也不要做其他检查。
