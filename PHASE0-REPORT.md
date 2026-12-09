# Phase 0 - Feasibility & Security Report — KhaiUSAGE

- **Ngày thực hiện:** 09/12/2026, 07:30–07:45 (GMT+7)
- **Người thực hiện:** Claude Code (agent), theo `KhaiUSAGE-PLAN.md` §3.3 và §14
- **Kết luận:** **GO** cho nguồn dữ liệu tự động qua StatusLine trên Claude Code **CLI**. VS Code extension và Claude Desktop: **NOT TESTED**.
- **Nghiệm thu:** Chủ dự án nghiệm thu **GO** ngày 09/12/2026. Phase 1 chưa bắt đầu, chờ cho phép riêng.
- **Repository:** chưa tạo; `C:\Source\Github\Kusage` không phải git repo, nên không có commit SHA. Report này là file duy nhất trong thư mục.

---

## 1. Environment / Versions / Account type

| Hạng mục | Giá trị | Nguồn |
|---|---|---|
| OS | Windows 11 Pro 10.0.26300, x64 | `Win32_OperatingSystem` |
| Timezone | `SE Asia Standard Time`, UTC+07:00 | `Get-TimeZone` |
| Claude Code CLI | **2.1.334** lúc probe. Auto-update lên **2.1.340** trong lúc probe (xem Warnings) | `claude --version` |
| VS Code extension | `anthropic.claude-code-2.1.337-win32-x64` (đã cài) | `~/.vscode/extensions` |
| Claude Desktop | đã cài (bản mới nhất `app-18.35363.2`) | `%LOCALAPPDATA%\AnthropicClaude` |
| .NET SDK | 10.0.400, 10.0.404 | `dotnet --list-sdks` |
| PowerShell | Windows PowerShell 5.1.26100 | `$PSVersionTable` |
| Account | `authMethod: claude.ai`, `apiProvider: firstParty`, **`subscriptionType: team`**, `planTier: other`. Email đã che, org ID không đưa vào report | `claude auth status` |

## 2. Scope & permissions

- Chủ dự án đã duyệt kế hoạch probe: Bước A (CLI qua `--settings`), Bước B (đối chiếu Usage), Bước D (report).
- **Bước C (VS Code / Desktop):** chủ dự án chọn bỏ qua, ghi NOT TESTED.
- **Không làm:** đọc `.credentials.json`, cookie hoặc token; gọi API không chính thức; sửa `~/.claude/settings.json` hoặc managed settings; tạo repo; commit/push; bắt đầu Phase 1.
- Chi phí quota thật: 1 prompt tối thiểu (`Reply with OK only`) để có API response đầu tiên.

## 3. Official documentation evidence

Nguồn: <https://code.claude.com/docs/en/statusline>, <https://code.claude.com/docs/en/settings>, <https://code.claude.com/docs/en/managed-settings>. Đọc ngày 09/12/2026.

| Nội dung | Docs nói |
|---|---|
| Ai nhận `rate_limits` | "only present for claude.ai Pro, Max, and Ultra subscribers, or behind a Claude apps gateway with spend limits, and only after the first API response" — **không nêu Team** |
| Trường | `rate_limits.five_hour` và `rate_limits.seven_day`, mỗi window gồm `used_percentage` (0–100) và `resets_at`. `spend_limit` chỉ có khi qua gateway |
| `resets_at` | **Unix epoch seconds** (số), không phải chuỗi ISO |
| Vắng mặt | Mỗi window có thể vắng độc lập. Window bị bỏ khi đã qua `resets_at` |
| Thời điểm gọi | Khi bắt đầu hoặc resume phiên, khi có assistant message mới, sau `/compact`, khi đổi permission mode, theo `refreshInterval`, và khi tới `resets_at`. Debounce 300ms |
| Chặn | `disableAllHooks`, `allowManagedHooksOnly` (managed), workspace chưa trust |
| Dữ liệu nhạy cảm trong stdin | `cwd`, `transcript_path`, `workspace.*` (gồm repo owner/name), `session_id`, `pr.url`, `worktree.*`, `cost.*` |
| VS Code / Desktop | Docs không nói statusLine có chạy ở đó hay không |

## 4. Existing configuration audit (redacted)

| File / vị trí | Kết quả |
|---|---|
| `~/.claude/settings.json` | Không có `statusLine`, `disableAllHooks` hay `hooks`. Chỉ có permissions, model, plugins, theme. SHA-256 `D59ACB03…6F62` |
| `C:\Program Files\ClaudeCode\managed-settings.json` và `managed-settings.d\` | Không tồn tại |
| Registry `HKLM` / `HKCU\SOFTWARE\Policies\ClaudeCode` | Không tồn tại |
| `~/.claude/remote-settings.json` | `{}` (không có policy server-managed) |
| `~/.claude/policy-limits.json` | Org chỉ tắt remote control, quick web setup, computer use và connector file upload/download. **Không** chặn statusLine hoặc hooks |
| Project `.claude/` | Không có |

→ Không có policy nào ngăn dùng statusLine cấp user.

## 5. Real StatusLine quota availability

**Phương pháp:** `claude --settings <probe-settings.json> "Reply with OK only"`, chạy tại `C:\Source\Github\Kusage`. File `probe-settings.json` chỉ chứa `statusLine` (gọi `probe.ps1`, `refreshInterval: 30`). Cờ `--settings` chỉ có hiệu lực cho phiên đó, nên không ghi gì vào file cấu hình. Script probe (Phụ lục A) chỉ ghi các trường trong allowlist.

**Log đã lọc (thời gian UTC):**

| receivedAtUtc | rate_limits | 5h used | 5h resets_at (epoch → GMT+7) | 7d used | 7d resets_at (epoch → GMT+7) |
|---|---|---|---|---|---|
| 00:41:39.76 | **vắng** (lần gọi đầu phiên) | – | – | – | – |
| 00:41:43.49 | có | 10 | 1796790000 → 09/12 11:20 | 7 | 1797346800 → 15/12 22:00 |
| 00:41:45.66 | có | 10 | như trên | 7 | như trên |
| 00:42:09.87 | có | 10 | như trên | 7 | như trên |
| 00:42:39.94 | có | 10 | như trên | 7 | như trên |
| 00:43:10.09 | có | 10 | như trên | 7 | như trên |
| 00:43:39.84 | có | 10 | như trên | 7 | như trên |

**Kết quả từng trường:**

| Trường | Có mặt | Kiểu thực tế | Ghi chú |
|---|---|---|---|
| `rate_limits` | Có, sau API response đầu tiên | object | Lần gọi lúc khởi động phiên không có (đúng như docs) |
| key con của `rate_limits` | `five_hour`, `seven_day` | – | Không có `spend_limit` |
| `five_hour.used_percentage` | Có | số nguyên (JSON number) | 10 |
| `five_hour.resets_at` | Có | epoch seconds (số nguyên) | 04:20 UTC |
| `seven_day.used_percentage` | Có | số nguyên | 7 |
| `seven_day.resets_at` | Có | epoch seconds | 15/12 15:00 UTC |
| `version` | Có | string | `2.1.334` |

**Quan sát:** `refreshInterval` gọi lại script đúng chu kỳ khoảng 30 giây. Giá trị không đổi khi không có message mới. Mỗi lần refresh chỉ render lại dữ liệu của API response gần nhất, không tạo request mới. Vì vậy độ mới thực của quota bằng thời điểm có API response cuối cùng, không phải thời điểm Collector nhận stdin.

**Kiểm thử an toàn của probe** (payload synthetic, trước khi chạy thật):

| Payload | stdout | exit |
|---|---|---|
| đầy đủ + trường mồi `SECRET_*` | `5h=38.5% 7d=76%` | 0 |
| không có `rate_limits` | `no rate_limits` | 0 |
| null, kiểu sai, epoch ngoài phạm vi, có `spend_limit` | `5h=? 7d=? spend=10%` | 0 |
| JSON hỏng | `error` (log chỉ ghi tên loại exception) | 0 |
| stdin rỗng | `no rate_limits` | 0 |

Grep log test và log thật không thấy `SECRET`, `cwd`, `transcript`, `session`, `workspace`, `Kusage` hay `Github`. Kết quả: **NO LEAKS**.

## 6. Comparison with official Usage page

Chủ dự án mở <https://claude.ai/settings/usage> sau khi probe chạy, đối chiếu với: 5h 10%, reset 11:20; tuần 7%, reset 22:00 ngày 15/12. Kết quả: **Khớp** (chủ dự án xác nhận). Bằng chứng ở dạng xác nhận của chủ dự án; report không lưu ảnh chụp màn hình.

## 7. CLI / VS Code / Desktop compatibility

| Môi trường | Kết quả |
|---|---|
| Claude Code CLI 2.1.334 (terminal, Windows) | **PASS** — statusLine chạy và có `rate_limits` |
| VS Code extension 2.1.337 | **NOT TESTED** — chủ dự án chọn bỏ qua |
| Claude Desktop (Code tab) | **NOT TESTED** — chủ dự án chọn bỏ qua |

Shell chạy lệnh statusLine trên Windows: dòng `powershell.exe -NoProfile -ExecutionPolicy Bypass -File …` chạy được. `Bypass` chỉ có hiệu lực trong tiến trình đó, không đổi ExecutionPolicy của máy.

## 8. Verified / Assumption / Unknown

| Hạng mục | Trạng thái |
|---|---|
| Tài khoản là Claude Team (`subscriptionType: team`) | Verified |
| StatusLine cung cấp `rate_limits.five_hour` và `seven_day` trên Team, CLI 2.1.334 | **Verified (thực nghiệm)** — docs chưa nêu Team |
| `resets_at` là epoch seconds, `used_percentage` là số | Verified (docs và thực nghiệm) |
| `rate_limits` vắng ở lần gọi đầu phiên, trước API response | Verified |
| Số liệu khớp trang Usage | Verified (chủ dự án xác nhận) |
| Không có managed policy chặn statusLine | Verified |
| `used_percentage` có thể là số thập phân | Assumption — docs nói 0–100, thực tế thấy số nguyên. Collector phải nhận cả hai |
| Hành vi khi gần hoặc chạm 100% và khi qua `resets_at` | Unknown — chưa quan sát |
| Các bản Claude Code sau 2.1.334 (đã auto-update lên 2.1.340) giữ nguyên hành vi | Unknown — chưa kiểm lại; với Team đây là hành vi chưa được ghi trong docs |
| StatusLine trong VS Code extension và Claude Desktop | Unknown (NOT TESTED) |
| Nhiều phiên đồng thời, nhiều tài khoản | Unknown — để Phase 1 |

## 9. Warnings & rollback

**Warnings**

1. **Team chưa có trong docs.** Dữ liệu có thật trên CLI 2.1.334, nhưng Anthropic không cam kết. Bản cập nhật sau có thể bỏ hoặc đổi trường này. KhaiUSAGE phải xử lý trường hợp `Unavailable` ngay từ đầu, và nên kiểm lại sau mỗi lần Claude Code cập nhật.
2. **Auto-update:** `autoUpdatesChannel: latest` đã nâng CLI từ 2.1.334 lên 2.1.340 trong lúc probe. Kết quả ở report này chỉ gắn với bản 2.1.334.
3. **Sửa plan gốc:** `resets_at` là epoch seconds, không phải ISO như ví dụ ở §3.1/§4.1. Schema `usage.json` của Phase 1 phải quy đổi epoch sang UTC.
4. **Độ mới dữ liệu:** quota chỉ cập nhật khi Claude Code có API response. Nếu không dùng Claude Code, snapshot sẽ cũ dần; ngưỡng Stale 5/15 phút trong §5.2 phản ánh đúng điều này.
5. **Lần gọi đầu phiên không có `rate_limits`.** Collector không được ghi đè snapshot hợp lệ bằng trạng thái "không có dữ liệu".
6. **Payload stdin chứa đường dẫn, repo, session.** Collector bắt buộc allowlist và không log payload thô (probe đã chứng minh cách làm này khả thi).
7. **Hiệu năng:** PowerShell 5.1 mất khoảng 0.5–1 giây khởi động cho mỗi lần gọi. Collector chính thức nên là exe .NET (theo plan) để nhẹ hơn.

**Rollback / dọn dẹp đã làm**

- `~/.claude/settings.json`: SHA-256 trước và sau probe trùng nhau (`D59ACB038A4AFA503E652544AF3F18ABE7B32DB27A65594893D155AFB9386F62`). **Không thay đổi.**
- Không tạo `.claude/` trong project. Không còn tiến trình probe nào chạy (đã kiểm `Win32_Process`).
- Tab terminal chạy phiên probe đã đóng.
- Thư mục probe tạm trong scratchpad (script, fixtures, log) đã xóa sau khi trích log vào report. Mã script nằm ở Phụ lục A để tái lập.

## 10. GO / NO-GO and next steps

**GO (có điều kiện)** — đạt exit gate của Phase 0: có nguồn dữ liệu tự động hợp lệ trên tài khoản Claude Team mục tiêu, qua cơ chế chính thức StatusLine của Claude Code CLI, khớp với trang Usage.

Điều kiện kèm theo:
- Phạm vi MVP: nguồn là **Claude Code CLI**. VS Code và Desktop chỉ được tuyên bố hỗ trợ sau khi test (Bước C).
- Phase 1 phải dùng `resets_at` dạng epoch, xử lý window vắng hoặc null, không ghi đè snapshot tốt bằng snapshot rỗng.
- Kiểm lại nguồn dữ liệu trên Claude Code bản mới nhất (2.1.340) trước khi bắt đầu Phase 1.

**Bước tiếp theo (cần chủ dự án cho phép):**
1. (Tùy chọn) Bước C: test VS Code extension và Claude Desktop.
2. Cập nhật `KhaiUSAGE-PLAN.md` §3.1/§4.1: `resets_at` là epoch, Team đã được xác minh trên CLI.
3. Quyết định tích hợp statusLine lâu dài (§7.1): hiện chưa có statusLine cũ, nên sẽ thêm mới một khóa `statusLine`, có backup và uninstall.
4. Sau khi được phép: Phase 1 — khởi tạo repo và Collector.

---

## Phụ lục A — `probe.ps1` (mã đã dùng, chỉ đọc stdin, không mạng)

```powershell
$ErrorActionPreference = 'Stop'
$outFile = $env:KHAIUSAGE_PROBE_OUT
if (-not $outFile) { $outFile = Join-Path $PSScriptRoot 'out\probe.jsonl' }
function Get-NumberOrNull($v) { if ($null -eq $v) { return $null }
  if ($v -is [int] -or $v -is [long] -or $v -is [double] -or $v -is [decimal]) { return [double]$v }; return $null }
function Get-TypeName($v) { if ($null -eq $v) { return 'null' }; return $v.GetType().Name }
$line = 'KhaiUSAGE probe | no rate_limits'
try {
  [Console]::InputEncoding = [System.Text.Encoding]::UTF8
  $raw = [Console]::In.ReadToEnd(); $j = $raw | ConvertFrom-Json; $raw = $null
  $rec = [ordered]@{ receivedAtUtc=[DateTime]::UtcNow.ToString('o'); ccVersion=$null; hasRateLimits=$false; rateLimitKeys=@(); windows=[ordered]@{} }
  if ($j.version -is [string] -and $j.version.Length -le 32) { $rec.ccVersion = $j.version }
  $rl = $j.rate_limits
  if ($null -ne $rl -and $rl -is [psobject]) {
    $rec.hasRateLimits = $true; $rec.rateLimitKeys = @($rl.PSObject.Properties | ForEach-Object { $_.Name }); $parts = @()
    foreach ($w in 'five_hour','seven_day','spend_limit') {
      $o = $rl.$w; if ($null -eq $o) { $rec.windows[$w] = 'absent'; continue }
      $u = $o.used_percentage; $r = $o.resets_at
      $info = [ordered]@{ keys=@($o.PSObject.Properties | ForEach-Object { $_.Name }); usedPercentage=Get-NumberOrNull $u; usedType=Get-TypeName $u
                          resetsAtEpoch=Get-NumberOrNull $r; resetsAtType=Get-TypeName $r; resetsAtUtc=$null; resetsAtLocal=$null }
      if ($null -ne $info.resetsAtEpoch) { try { $dto = [DateTimeOffset]::FromUnixTimeSeconds([int64][math]::Floor($info.resetsAtEpoch))
          $info.resetsAtUtc = $dto.UtcDateTime.ToString('o'); $info.resetsAtLocal = $dto.ToLocalTime().ToString('yyyy-MM-dd HH:mm:ss zzz') } catch { $info.resetsAtUtc = 'out-of-range' } }
      $rec.windows[$w] = $info
      $label = @{ five_hour='5h'; seven_day='7d'; spend_limit='spend' }[$w]
      if ($null -ne $info.usedPercentage) { $parts += ('{0}={1}%' -f $label, [math]::Round($info.usedPercentage,1)) } else { $parts += ('{0}=?' -f $label) }
    }
    $line = 'KhaiUSAGE probe | ' + ($parts -join ' ')
  }
  $j = $null
  Add-Content -Path $outFile -Value ($rec | ConvertTo-Json -Compress -Depth 6) -Encoding UTF8
} catch {
  try { Add-Content -Path $outFile -Value (([ordered]@{ receivedAtUtc=[DateTime]::UtcNow.ToString('o'); error=$_.Exception.GetType().FullName }) | ConvertTo-Json -Compress) -Encoding UTF8 } catch { }
  $line = 'KhaiUSAGE probe | error'
}
Write-Output $line; exit 0
```

`probe-settings.json` (truyền qua `claude --settings`, không ghi vào cấu hình):

```json
{ "statusLine": { "type": "command",
  "command": "powershell.exe -NoProfile -ExecutionPolicy Bypass -File <scratchpad>/khaiusage-probe/probe.ps1",
  "refreshInterval": 30 } }
```
