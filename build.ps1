$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$cache = Join-Path $PSScriptRoot 'build'
$out = Join-Path $PSScriptRoot 'out'
$tar = "$env:windir\System32\tar.exe"
$framework = "$env:windir\Microsoft.NET\Framework64\v4.0.30319"
New-Item -ItemType Directory -Path $cache, $out -Force | Out-Null

function Get-VerifiedArchive($Url, $Hash) {
    $file = Join-Path $cache ($Url.Split('/')[-1])
    if (!(Test-Path $file) -or (Get-FileHash $file).Hash -ne $Hash) {
        Write-Host "Downloading $Url"
        for ($attempt = 1; $attempt -le 3; $attempt++) {
            try {
                Invoke-WebRequest -UseBasicParsing -Uri $Url -OutFile "$file.part" -TimeoutSec 600
                if ((Get-FileHash "$file.part").Hash -ne $Hash) { throw "Bad SHA256 for $Url" }
                Move-Item -LiteralPath "$file.part" -Destination $file -Force
                break
            } catch {
                if ($attempt -eq 3) { throw }
                Start-Sleep -Seconds 2
            }
        }
    }
    return $file
}

function Expand-Library($Id, $Version, $Folder, $Hash) {
    $url = "https://api.nuget.org/v3-flatcontainer/$Id/$Version/$Id.$Version.nupkg"
    $file = Get-VerifiedArchive $url $Hash
    & $tar -xf $file -C $out "--strip-components=$($Folder.Split('/').Length)" "$Folder/*.dll"
    if ($LASTEXITCODE) { throw "Cannot extract $file" }
}

Expand-Library 'org.k2fsa.sherpa.onnx' '2.0.4' 'lib/net45' '899D99B2D6DAC47490771872C9317238077FD2A931B2DF705D82620EE820687D'
Expand-Library 'org.k2fsa.sherpa.onnx.runtime.win-x64' '2.0.4' 'runtimes/win-x64/native' '0BE6EC94FF038281433A58A7F88D28F44EFD33F6B2E7D72D2200E02DF3F7D40D'
Expand-Library 'naudio.core' '2.2.1' 'lib/netstandard2.0' '794645DBFD30E4880663D52D9D9224D55C301FA54228FF623C95D572C7887347'
Expand-Library 'naudio.winmm' '2.2.1' 'lib/netstandard2.0' '48DA978D715F219489C050EE8C32C64F80FF73718EBA237EBCBC636BA5902BE3'
$model = 'sherpa-onnx-kws-zipformer-zh-en-3M-2025-12-20'
$file = Get-VerifiedArchive "https://github.com/k2-fsa/sherpa-onnx/releases/download/kws-models/$model.tar.bz2" '68447F4FBC67E70EEE3A93961F36E81E98F47AEF73CE7E7CA00885C6CD3616A6'
& $tar -xf $file -C $out --strip-components=1 "$model/tokens.txt" "$model/en.phone" "$model/*-chunk-16-left-64.int8.onnx" "$model/decoder-*-chunk-16-left-64.onnx"
if ($LASTEXITCODE) { throw 'Cannot extract KWS model' }
$asrBase = 'https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models'
$vad = Get-VerifiedArchive "$asrBase/silero_vad.onnx" '9E2449E1087496D8D4CABA907F23E0BD3F78D91FA552479BB9C23AC09CBB1FD6'
Copy-Item -LiteralPath $vad -Destination $out -Force
$asr = 'sherpa-onnx-sense-voice-zh-en-ja-ko-yue-int8-2025-09-09'
$file = Get-VerifiedArchive "$asrBase/$asr.tar.bz2" '7305F7905BFCF77FA0B39388A313F3DA35C68D971661A65475B56FB2162C8E63'
if (!(Test-Path "$cache\$asr\model.int8.onnx") -or !(Test-Path "$cache\$asr\tokens.txt")) {
    & $tar -xf $file -C $cache "$asr/model.int8.onnx" "$asr/tokens.txt"
    if ($LASTEXITCODE) { throw 'Cannot extract dictation model' }
}
Copy-Item "$cache\$asr\model.int8.onnx" "$out\dictation.onnx" -Force
Copy-Item "$cache\$asr\tokens.txt" "$out\dictation.tokens" -Force
$pinyin = Get-VerifiedArchive 'https://files.pythonhosted.org/packages/b9/7b/4cabc76fcc21c3c7d5c671d8783984d30ac9d3bb387c4ba784fca3cdfa3a/pypinyin-0.55.0-py2.py3-none-any.whl' 'D53B1E8AD2CDB815FB2CB604ED3123372F5A28C6F447571244ACA36FC62A286F'
& $tar -xf $pinyin -C $cache 'pypinyin/*.json' 'pypinyin-0.55.0.dist-info/licenses/LICENSE.txt'
if ($LASTEXITCODE) { throw 'Cannot extract pronunciation dictionaries' }
Copy-Item "$cache\pypinyin-0.55.0.dist-info\licenses\LICENSE.txt" "$out\pypinyin-LICENSE.txt" -Force
& "$framework\csc.exe" /nologo /codepage:65001 /r:System.Web.Extensions.dll "/out:$cache\BuildLexicon.exe" "$PSScriptRoot\BuildLexicon.cs"
if ($LASTEXITCODE) { throw 'Cannot compile BuildLexicon' }
& "$cache\BuildLexicon.exe" "$cache\pypinyin\pinyin_dict.json" "$cache\pypinyin\phrases_dict.json" "$out\zh.phone"
if ($LASTEXITCODE) { throw 'Cannot build Mandarin dictionary' }
Copy-Item "$PSScriptRoot\keywords.txt" $out -Force
$speech = (Get-ChildItem "$env:windir\Microsoft.NET\assembly\GAC_MSIL\System.Speech\*\System.Speech.dll" | Select-Object -First 1).FullName
$refs = @("/r:$framework\netstandard.dll", "/r:$speech", "/r:$out\sherpa-onnx.dll", "/r:$out\NAudio.Core.dll", "/r:$out\NAudio.WinMM.dll")
function Build-Program($Target, $Program, $Files) {
    & "$framework\csc.exe" /nologo /platform:x64 /optimize+ /codepage:65001 "/target:$Target" "/out:$out\$Program.exe" "/win32icon:$cache\wake.ico" @refs @Files
    if ($LASTEXITCODE) { throw "Compilation of $Program failed" }
}
Add-Type -AssemblyName System.Drawing
$bitmap = [Drawing.Bitmap]::new(64,64)
$graphics = [Drawing.Graphics]::FromImage($bitmap)
$graphics.SmoothingMode = 'AntiAlias'
$fill = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(13,112,105))
$pen = [Drawing.Pen]::new([Drawing.Color]::White,5)
$pen.StartCap = $pen.EndCap = 'Round'
$graphics.FillEllipse($fill, 1, 1, 62, 62)
$heights = 5,12,18,10,4
for ($i = 0; $i -lt 5; $i++) {
    $x = 12 + 10*$i
    $graphics.DrawLine($pen, $x, (32-$heights[$i]), $x, (32+$heights[$i]))
}
$icon = [Drawing.Icon]::FromHandle($bitmap.GetHicon())
$stream = [IO.File]::Create("$cache\wake.ico")
try { $icon.Save($stream) }
finally { $stream.Dispose(); $icon.Dispose(); $bitmap.Dispose(); $pen.Dispose(); $fill.Dispose(); $graphics.Dispose() }
$refs += @("/r:$framework\System.Runtime.dll", "/r:$framework\System.Runtime.WindowsRuntime.dll", "/r:$framework\System.Runtime.InteropServices.WindowsRuntime.dll", "/r:$framework\System.Threading.Tasks.dll", "/r:$env:windir\System32\WinMetadata\Windows.System.winmd", "/r:$env:windir\System32\WinMetadata\Windows.Foundation.winmd")
$common = @("$PSScriptRoot\WakeDetector.cs", "$PSScriptRoot\WakePhrase.cs", "$PSScriptRoot\Pronunciation.cs", "$PSScriptRoot\Dictation.cs")
Build-Program 'winexe' 'CodexWake' ($common + @("$PSScriptRoot\Program.cs", "$PSScriptRoot\WakeTray.cs", "$PSScriptRoot\CodexAction.cs", "$PSScriptRoot\PhraseForm.cs", "$PSScriptRoot\DictationForm.cs"))
Build-Program 'exe' 'TestWake' ($common + @("$PSScriptRoot\TestWake.cs"))
