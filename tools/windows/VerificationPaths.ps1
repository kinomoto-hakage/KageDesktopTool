function Assert-VerificationPath([string]$Path, [string]$Root, [switch]$AllowRoot) {
    $resolved = [IO.Path]::GetFullPath($Path)
    $boundary = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($Root))
    if (-not $resolved.StartsWith($boundary + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -and -not ($AllowRoot -and $resolved -eq $boundary)) {
        throw "路径越过指定验证范围：$resolved"
    }
    $current = $resolved
    while ($current.Length -ge $boundary.Length) {
        if (Test-Path -LiteralPath $current) {
            if ((Get-Item -LiteralPath $current -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "验证路径含重解析点：$current" }
        }
        if ($current -eq $boundary) { break }
        $current = [IO.Path]::GetDirectoryName($current)
    }
    return $resolved
}

function Get-VerificationFiles([string]$Root) {
    $pending = [Collections.Generic.Stack[string]]::new()
    $pending.Push((Assert-VerificationPath $Root $Root -AllowRoot))
    while ($pending.Count) {
        foreach ($item in Get-ChildItem -LiteralPath $pending.Pop() -Force) {
            if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "证据目录含重解析点：$($item.FullName)" }
            if ($item.PSIsContainer) { $pending.Push($item.FullName) } else { $item }
        }
    }
}
