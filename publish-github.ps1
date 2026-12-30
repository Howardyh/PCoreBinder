# 使用 Windows PowerShell 5.1 从当前 main 提交发布 PCoreBinder v1.0.0。
$ErrorActionPreference = 'Stop'

function Assert-CommandSuccess([string]$Action, [string]$Hint = '') {
    if ($LASTEXITCODE -ne 0) {
        throw "未能$Action（退出码 $LASTEXITCODE），发布已停止。$Hint"
    }
}

function Assert-Origin([string]$Repository) {
    # 同时检查读取地址和有效推送地址，拒绝额外的推送目标。
    $fetchUrls = @(git remote get-url --all origin)
    Assert-CommandSuccess '读取 origin'
    $pushUrls = @(git remote get-url --push --all origin)
    Assert-CommandSuccess '读取 origin 推送地址'
    $expected = '^(?:https://github\.com/|git@github\.com:|ssh://git@github\.com/)' +
                [regex]::Escape($Repository) + '(?:\.git)?/?$'
    if ($fetchUrls.Count -ne 1 -or $pushUrls.Count -ne 1 -or
        $fetchUrls[0] -notmatch $expected -or $pushUrls[0] -notmatch $expected) {
        throw "origin 必须只指向 github.com/$Repository，请核对当前账号及远程地址。"
    }
}

$previousHost = $env:GH_HOST
Push-Location -LiteralPath $PSScriptRoot
try {
    $env:GH_HOST = 'github.com'
    $gh = (Get-Command gh.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1).Source
    if (-not $gh) { $gh = Join-Path $env:ProgramFiles 'GitHub CLI\gh.exe' }
    if (-not (Test-Path -LiteralPath $gh -PathType Leaf)) { throw '未找到 GitHub CLI，请先安装 gh。' }
    if (-not (Get-Command git.exe -CommandType Application -ErrorAction SilentlyContinue)) { throw '请先安装 Git。' }

    & $gh auth status --hostname github.com
    Assert-CommandSuccess '检查 GitHub 登录状态' '请检查网络和登录状态，必要时执行 gh auth login。'
    $owner = & $gh api user --jq .login
    Assert-CommandSuccess '确认 GitHub 账号'
    if ($owner -notmatch '^[a-zA-Z0-9][a-zA-Z0-9_-]*$') { throw '无法确认 GitHub 账号。' }
    $repo = "$owner/PCoreBinder"

    $root = git rev-parse --show-toplevel
    Assert-CommandSuccess '定位 Git 仓库'
    if ([IO.Path]::GetFullPath($root) -ne $PSScriptRoot) { throw '请将脚本放在 PCoreBinder 仓库根目录。' }
    $head = git rev-parse --verify HEAD
    Assert-CommandSuccess '读取 HEAD' '请先创建本地提交。'
    $branch = git symbolic-ref --short HEAD
    Assert-CommandSuccess '检查分支'
    if ($branch -cne 'main') { throw '请切换到 main 分支后发布。' }
    $changes = git status --porcelain --untracked-files=all
    Assert-CommandSuccess '检查工作区'
    if ($changes) { throw '工作区有未提交的文件，请先审查 git status。' }
    $ignored = git ls-files --cached --ignored --exclude-from=.gitignore
    Assert-CommandSuccess '检查已跟踪的本地文件'
    if ($ignored) { throw '发现已被 Git 跟踪的忽略文件，请先检查本地配置及构建产物。' }

    $exe = Join-Path $PSScriptRoot 'PCoreBinder.exe'
    if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) { throw '找不到 PCoreBinder.exe，请先运行 build.ps1。' }
    try {
        $assembly = [Reflection.AssemblyName]::GetAssemblyName($exe)
    } catch {
        throw '无法读取 PCoreBinder.exe 的程序集信息，请确认文件完整并重新构建。'
    }
    if ($assembly.Name -cne 'PCoreBinder' -or $assembly.Version -ne [version]'1.0.0.0') {
        throw '程序名称或版本与 v1.0.0 不符，请从当前提交重新构建。'
    }
    $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $exe).Hash
    Write-Host "发布目标为 $repo，提交为 $head"
    Write-Host "PCoreBinder.exe 的 SHA-256 为 $hash"

    $remotes = @(git remote)
    Assert-CommandSuccess '检查 Git 远程仓库'
    if ($remotes -contains 'origin') {
        Assert-Origin $repo
        git push -u origin main
        Assert-CommandSuccess '推送 main'
    } else {
        Write-Host "即将创建公开仓库 $repo 并推送 main。"
        & $gh repo create PCoreBinder --public --source=. --remote=origin --push
        Assert-CommandSuccess '创建公开仓库并推送'
        Assert-Origin $repo
    }

    # 读取轻量标签和附注标签指向的实际提交。查询失败时不可推断 Release 不存在。
    $refs = @(git ls-remote origin refs/heads/main refs/tags/v1.0.0 'refs/tags/v1.0.0^{}')
    Assert-CommandSuccess '核对远程分支与标签'
    $commits = @{}
    foreach ($line in $refs) {
        $sha, $ref = $line -split '\s+', 2
        $commits[$ref] = $sha
    }
    if ($commits['refs/heads/main'] -ne $head) { throw '远程 main 与本地提交不一致。' }
    $tagCommit = $commits['refs/tags/v1.0.0^{}']
    if (-not $tagCommit) { $tagCommit = $commits['refs/tags/v1.0.0'] }
    if ($tagCommit -and $tagCommit -ne $head) { throw '远程 v1.0.0 指向其他提交，拒绝替换该版本附件。' }

    $releases = @(& $gh api --paginate "repos/$repo/releases?per_page=100" --jq '.[].tag_name')
    Assert-CommandSuccess '查询 GitHub Release'
    if ((Get-FileHash -Algorithm SHA256 -LiteralPath $exe).Hash -ne $hash) { throw '发布期间程序文件发生变化。' }
    if ($releases -ccontains 'v1.0.0') {
        if (-not $tagCommit) { throw '已有 Release 缺少对应标签，拒绝覆盖附件。' }
        Write-Host '版本已存在，更新同名附件。'
        & $gh release upload v1.0.0 .\PCoreBinder.exe --clobber --repo $repo
        Assert-CommandSuccess '更新 Release 附件'
    } else {
        & $gh release create v1.0.0 .\PCoreBinder.exe --title "PCoreBinder v1.0.0" --notes "单文件轻量级 Windows 11 WinUI 3 风格游戏大核自动绑定与后台压小核常驻工具" --target $head --repo $repo
        Assert-CommandSuccess '创建 Release'
    }
    Write-Host "发布完成 https://github.com/$repo/releases/tag/v1.0.0" -ForegroundColor Green
} finally {
    $env:GH_HOST = $previousHost
    Pop-Location
}
