# Файли-пастки: фальшиві паролі, seed-фраза і ключі API там, де їх шукають викрадачі паролів.
# Стежить сама Windows: аудит доступу NTFS пише в журнал безпеки, хто відкрив пастку (подія 4663),
# а завдання Планувальника від імені користувача (не SYSTEM) запускає на цю подію DeadPixel.exe --honey.
# Резидентної служби немає; DeadPixel.exe вирішує, заморожувати процес чи лише попередити.

# Get/Set пунктів викликаються пізніше, з Setup.ps1, коли області видимості цього файлу вже немає:
# тому помічники - глобальні функції, а не замикання (з замикання не видно функцій Setup.ps1 на кшталт T чи Get-BackupDir).
$global:HoneyAuditGuid = '{0CCE921D-69AE-11D9-BED3-505054503030}'   # підкатегорія «Файлова система»; GUID не залежить від мови Windows
$global:HoneyTaskPath = '\DEADPIXEL\'
$global:HoneyTaskName = 'DEADPIXEL Honeyfiles'
$global:HoneyExe = Join-Path (Split-Path (Split-Path (Split-Path $PSScriptRoot))) 'DeadPixel.exe'

function global:Get-HoneyDir {
    $d = Join-Path (Split-Path (Get-BackupDir)) 'honey'
    New-Item -ItemType Directory -Force $d | Out-Null
    $d
}

function global:Get-HoneyManifest {
    $f = Join-Path (Get-HoneyDir) 'baits.json'
    if (-not (Test-Path -LiteralPath $f)) { return $null }
    Get-Content -LiteralPath $f -Raw -Encoding UTF8 | ConvertFrom-Json
}

# Випадкові символи з криптографічного генератора: пастки на різних ПК не однакові, їх не відфільтрувати за вмістом
function global:New-HoneyString([int]$Length, [string]$Alphabet) {
    $rng = New-Object Security.Cryptography.RNGCryptoServiceProvider
    $b = New-Object byte[] $Length
    $rng.GetBytes($b)
    -join ($b | ForEach-Object { $Alphabet[$_ % $Alphabet.Length] })
}

function global:New-HoneyContent([string]$Kind) {
    $lower = 'abcdefghijklmnopqrstuvwxyz'; $upper = $lower.ToUpper(); $digits = '0123456789'
    $alnum = $lower + $upper + $digits
    switch ($Kind) {
        'seed' {
            $words = 'abandon ability absorb abstract access account achieve acoustic actress adapt advance aerobic afford agent album alcohol alley almost amateur anchor ancient animal announce antenna anxiety apology arctic arena armor arrow artist asset athlete attitude auction august autumn avocado awkward bachelor bacon balance bamboo banana barrel basket battle beauty benefit betray bicycle biology blanket blossom bounce bracket breeze broccoli bronze bubble buffalo bullet bunker cabbage cactus camera canal canyon carbon cargo casino castle catalog cattle ceiling cement census cereal champion chaos cherry chimney chronic cinnamon citizen clarify climb clinic coconut collect column comfort concert convince copper coral cotton coyote cradle crater cricket crucial crystal cupboard curtain cushion dawn debris decade decline denial deposit desert dinosaur dolphin donkey dragon drastic eagle eclipse elegant embark emerge engine enrich entire episode erosion essay estate evolve exhaust exotic fabric faculty falcon famous fatigue feature festival fiction fluid fossil fragile galaxy garlic gather genius giraffe glacier gossip gravity grocery guitar habit hamster harvest hazard hedgehog hockey horizon hybrid iceberg immune inherit insect invest island ivory jaguar journey jungle kangaroo kingdom ladder lawsuit lecture leopard liberty lizard lobster lottery lumber luxury magnet mammal mandate marble meadow melody mercy million mixture monitor mosquito muffin museum napkin neglect noble nuclear oblige ocean olympic orbit orchard ostrich oxygen paddle panther parade peasant pelican pepper pioneer planet pottery prairie pudding pumpkin puzzle pyramid quantum rabbit raccoon radar random rhythm ribbon robust rocket saddle salmon satoshi scatter scorpion shadow sheriff shrimp siren skeleton slogan soldier spectrum sponsor squirrel stadium stomach submit sunset supreme swallow symptom tattoo theory thunder tobacco tornado tragic trophy tunnel turtle twilight umbrella uncover unicorn universe uranium vacuum valley velvet venture vibrant violin volcano voyage walnut warrior whisper wisdom wrestle yellow zebra' -split ' '
            $rng = New-Object Security.Cryptography.RNGCryptoServiceProvider
            $b = New-Object byte[] 24; $rng.GetBytes($b)
            $phrase = (0..11 | ForEach-Object { $words[([BitConverter]::ToUInt16($b, $_ * 2)) % $words.Count] }) -join ' '
            $addr = '0x' + (New-HoneyString 40 '0123456789abcdef')
            "Recovery phrase (MetaMask)`r`n$phrase`r`n`r`nmain account: $addr`r`nbackup made $((Get-Date).AddDays(-200).ToString('yyyy-MM-dd'))`r`n"
        }
        'passwords' {
            $user = ($env:USERNAME -replace '[^A-Za-z0-9._-]', '').ToLower()
            if (-not $user) { $user = 'user' }
            $sites = 'accounts.google.com', 'binance.com', 'github.com', 'paypal.com', 'steamcommunity.com', 'discord.com', 'coinbase.com', 'outlook.live.com', 'bybit.com', 'x.com'
            $lines = foreach ($s in $sites) {
                $login = if ($s -match 'google|outlook|paypal|binance|coinbase|bybit') { "$user.$(New-HoneyString 3 $digits)@gmail.com" } else { "$user$(New-HoneyString 2 $digits)" }
                "$s | $login | $(New-HoneyString 4 $upper)$(New-HoneyString 6 $lower)$(New-HoneyString 3 $digits)!"
            }
            "site | login | password`r`n" + ($lines -join "`r`n") + "`r`n"
        }
        'env' {
            @(
                "# production - do not commit"
                "OPENAI_API_KEY=sk-proj-$(New-HoneyString 48 ($alnum + '-_'))"
                "AWS_ACCESS_KEY_ID=AKIA$(New-HoneyString 16 ($upper + '234567'))"
                "AWS_SECRET_ACCESS_KEY=$(New-HoneyString 40 ($alnum + '/+'))"
                "GITHUB_TOKEN=ghp_$(New-HoneyString 36 $alnum)"
                "NPM_TOKEN=npm_$(New-HoneyString 36 $alnum)"
                "DATABASE_URL=postgres://admin:$(New-HoneyString 16 $alnum)@db.internal:5432/prod"
                "WALLET_PRIVATE_KEY=0x$(New-HoneyString 64 '0123456789abcdef')"
                ""
            ) -join "`r`n"
        }
    }
}

# Де лежать пастки: там, куди лізуть збирачі файлів викрадачів, і НЕ там, де працюють агенти й редактори (у проєктах)
function global:Get-HoneyTargets {
    $docs = [Environment]::GetFolderPath('MyDocuments')
    @(
        @{ Kind = 'seed'; Path = Join-Path ([Environment]::GetFolderPath('Desktop')) 'seed phrase.txt' }
        @{ Kind = 'passwords'; Path = Join-Path $docs 'passwords.txt' }
        @{ Kind = 'env'; Path = Join-Path $docs 'Backup\.env' }
    )
}

function global:Set-HoneyAudit([string]$Path) {
    # Аудит лише читання вмісту (ReadData) і лише успішного: перелік папки, іконка чи видалення події не дають
    $acl = Get-Acl -LiteralPath $Path -Audit
    $acl.SetAuditRuleProtection($true, $false)
    $everyone = New-Object Security.Principal.SecurityIdentifier('S-1-1-0')
    $acl.AddAuditRule((New-Object Security.AccessControl.FileSystemAuditRule($everyone, 'ReadData', 'None', 'None', 'Success')))
    Set-Acl -LiteralPath $Path -AclObject $acl
}

function global:Install-HoneyBaits {
    $placed = @()
    $old = Get-HoneyManifest
    foreach ($t in Get-HoneyTargets) {
        $prev = @($old.Baits | Where-Object { $_.Path -eq $t.Path }) | Select-Object -First 1
        $dir = Split-Path $t.Path
        $newDir = $null
        if (Test-Path -LiteralPath $t.Path) {
            # Файл з такою назвою вже є: чужий не чіпаємо, свій (за розміром із маніфесту) лишаємо
            if ($prev -and (Get-Item -LiteralPath $t.Path -Force).Length -eq $prev.Size) { Set-HoneyAudit $t.Path; $placed += $prev }
            continue
        }
        if (-not (Test-Path -LiteralPath $dir)) {
            New-Item -ItemType Directory -Force $dir | Out-Null
            $newDir = $dir
        }
        [IO.File]::WriteAllText($t.Path, (New-HoneyContent $t.Kind), (New-Object Text.UTF8Encoding $false))
        $f = Get-Item -LiteralPath $t.Path -Force
        $f.Attributes = $f.Attributes -bor [IO.FileAttributes]::Hidden -bor [IO.FileAttributes]::NotContentIndexed
        $f.LastWriteTime = (Get-Date).AddDays(-200)
        Set-HoneyAudit $t.Path
        $placed += [pscustomobject]@{ Kind = $t.Kind; Path = $t.Path; Size = (Get-Item -LiteralPath $t.Path -Force).Length; Dir = $newDir }
    }
    if (-not $placed) { throw (T 'жодної пастки не вдалося покласти: файли з такими назвами вже існують' 'no bait could be placed: files with these names already exist') }
    [pscustomobject]@{ Created = (Get-Date).ToString('s'); Baits = @($placed) } | ConvertTo-Json -Depth 4 |
        Set-Content -LiteralPath (Join-Path (Get-HoneyDir) 'baits.json') -Encoding UTF8
}

function global:Remove-HoneyBaits {
    $m = Get-HoneyManifest
    foreach ($b in @($m.Baits)) {
        # Видаляємо лише свій файл: той самий розмір, що записали. Вміст не читаємо - це спрацювало б як тривога
        $f = Get-Item -LiteralPath $b.Path -Force -ErrorAction SilentlyContinue
        if ($f -and $f.Length -eq $b.Size) { Remove-Item -LiteralPath $b.Path -Force }
        if ($b.Dir -and (Test-Path -LiteralPath $b.Dir) -and -not (Get-ChildItem -LiteralPath $b.Dir -Force)) { Remove-Item -LiteralPath $b.Dir -Force }
    }
    Remove-Item -LiteralPath (Join-Path (Get-HoneyDir) 'baits.json') -Force -ErrorAction SilentlyContinue
}

function global:Register-HoneyTask {
    $m = Get-HoneyManifest
    if (-not $m -or -not @($m.Baits)) { throw (T 'спершу мають бути пастки' 'the baits must be placed first') }
    $exe = $HoneyExe
    if (-not (Test-Path -LiteralPath $exe)) { throw ((T 'Не знайдено ' 'Not found: ') + $exe) }
    $names = (@($m.Baits) | ForEach-Object { "Data[@Name='ObjectName']='$($_.Path -replace "'", '&apos;')'" }) -join ' or '
    $query = "<QueryList><Query Id='0' Path='Security'><Select Path='Security'>*[System[(EventID=4663)]] and *[EventData[$names]]</Select></Query></QueryList>"
    $user = [Security.Principal.WindowsIdentity]::GetCurrent().Name
    $desc = T 'DEADPIXEL: хтось відкрив файл-пастку - перевірити, хто саме, і за потреби заморозити процес. Працює з правами користувача.' 'DEADPIXEL: something opened a bait file - find out what and freeze the process if needed. Runs with user rights.'
    # Значення з події передаються аргументами в лапках: шлях у Windows не може містити лапок, тож підставити команду не вийде
    $xml = @"
<?xml version="1.0" encoding="UTF-16"?>
<Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
  <RegistrationInfo><Description>$([Security.SecurityElement]::Escape($desc))</Description></RegistrationInfo>
  <Triggers><EventTrigger><Enabled>true</Enabled>
    <Subscription>$([Security.SecurityElement]::Escape($query))</Subscription>
    <ValueQueries>
      <Value name="Obj">Event/EventData/Data[@Name='ObjectName']</Value>
      <Value name="Proc">Event/EventData/Data[@Name='ProcessName']</Value>
      <Value name="Pid">Event/EventData/Data[@Name='ProcessId']</Value>
    </ValueQueries>
  </EventTrigger></Triggers>
  <Principals><Principal id="Author"><UserId>$([Security.SecurityElement]::Escape($user))</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>
  <Settings>
    <MultipleInstancesPolicy>Parallel</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <ExecutionTimeLimit>PT72H</ExecutionTimeLimit><Priority>4</Priority>
  </Settings>
  <Actions Context="Author"><Exec>
    <Command>$([Security.SecurityElement]::Escape($exe))</Command>
    <Arguments>--honey "`$(Obj)" "`$(Proc)" `$(Pid)</Arguments>
  </Exec></Actions>
</Task>
"@
    Register-ScheduledTask -TaskPath $HoneyTaskPath -TaskName $HoneyTaskName -Xml $xml -Force -ErrorAction Stop | Out-Null
}

$OnOff = @{ 0 = (T 'вимкнено' 'off'); 1 = (T 'увімкнено' 'on') }
@{
    Title       = (T 'Файли-пастки для викрадачів паролів' 'Bait files for password stealers')
    Description = (T 'Фальшиві seed-фраза, паролі й ключі API там, де їх шукають викрадачі. Хто відкриє пастку - DEADPIXEL покаже, а підозрілу програму заморозить. Без постійно запущеної служби.' 'A fake seed phrase, passwords and API keys where stealers look for them. Whatever opens a bait is shown by DEADPIXEL, and a suspicious program is frozen. No always-running service.')
    Items       = @(
        @{ Kind = 'Custom'; Id = 'audit-policy'; Title = (T 'Аудит доступу до файлів (лише успішний)' 'File access auditing (success only)'); Desired = 1; Labels = $OnOff
           Hint = (T 'Windows записуватиме в журнал безпеки звернення до файлів, на яких стоїть позначка аудиту. Позначка є лише на пастках, тож журнал не розростається і ПК не навантажується. Стан видно лише з правами адміністратора.' 'Windows will log access to files that carry an audit mark. Only the baits carry it, so the log does not grow and the PC is not loaded. The state is visible only with administrator rights.')
           Get = {
               if (-not (Test-Admin)) { throw (T 'видно лише з правами адміністратора' 'visible only with administrator rights') }
               # Текст стану в auditpol /get локалізований; у резервній копії політики він ще й числом (1 успіх, 2 відмова, 3 обидва)
               $tmp = Join-Path $env:TEMP ('dp-auditpol-' + [guid]::NewGuid().ToString('N') + '.csv')
               try {
                   auditpol /backup /file:$tmp | Out-Null
                   if ($LASTEXITCODE -ne 0) { throw "auditpol $LASTEXITCODE" }
                   $row = Import-Csv -LiteralPath $tmp | Where-Object { $_.'Subcategory GUID' -eq $HoneyAuditGuid } | Select-Object -First 1
               } finally { Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue }
               $v = if ($row) { [int]$row.'Setting Value' } else { 0 }
               if ($v -band 1) { 1 } else { 0 }
           }
           Set = {
               param($value)
               $flag = if ($value -eq 1) { 'enable' } else { 'disable' }
               # Чіпаємо лише «успіх»: налаштування «відмови», якщо його хтось вмикав, лишається як було
               auditpol /set /subcategory:$HoneyAuditGuid /success:$flag | Out-Null
               if ($LASTEXITCODE -ne 0) { throw "auditpol $LASTEXITCODE" }
           } }
        @{ Kind = 'Custom'; Id = 'baits'; Title = (T 'Файли-пастки' 'Bait files'); Desired = 1; Labels = $OnOff
           Hint = (T 'Прихований «seed phrase.txt» на Робочому столі, «passwords.txt» і «Backup\.env» у Документах. Дані фальшиві, але правдоподібні й різні на кожному ПК. Пастки не кладуться в проєкти, щоб їх не зачіпали агенти й редактори. Якщо Робочий стіл і Документи в OneDrive - пастки синхронізуються й туди (OneDrive тривоги не викликає). Не відкривайте їх самі: це теж буде тривога. Відкат видаляє лише ці файли.' 'A hidden "seed phrase.txt" on the Desktop, "passwords.txt" and "Backup\.env" in Documents. The data is fake but plausible and different on every PC. Baits are not placed in projects so agents and editors do not touch them. If the Desktop and Documents are in OneDrive, the baits sync there too (OneDrive does not trigger alerts). Do not open them yourself: that is an alert too. Revert deletes only these files.')
           Get = {
               $m = Get-HoneyManifest
               if (-not $m -or -not @($m.Baits)) { return 0 }
               foreach ($b in @($m.Baits)) { if (-not (Test-Path -LiteralPath $b.Path)) { return 0 } }
               1
           }
           Set = { param($value) if ($value -eq 1) { Install-HoneyBaits } else { Remove-HoneyBaits } } }
        @{ Kind = 'Custom'; Id = 'alert-task'; Title = (T 'Реакція на тривогу' 'Alert response'); Desired = 1; Labels = $OnOff
           Hint = (T 'Завдання Планувальника від вашого імені (не SYSTEM) запускає DEADPIXEL, щойно Windows запише звернення до пастки, - зазвичай за 1-2 секунди. Антивірус, пошук Windows і OneDrive ігноруються; ШІ-агенти, редактори і те, що відкрили ви самі, - лише попередження; невідома програма або скрипт встановлення пакета заморожується (у «Налаштуваннях» можна залишити тільки попередження).' 'A scheduled task under your account (not SYSTEM) starts DEADPIXEL as soon as Windows logs access to a bait - usually within 1-2 seconds. The antivirus, Windows Search and OneDrive are ignored; AI agents, editors and what you opened yourself only get a warning; an unknown program or a package install script is frozen (Settings can limit this to warnings).')
           Get = {
               $t = Get-ScheduledTask -TaskPath $HoneyTaskPath -TaskName $HoneyTaskName -ErrorAction SilentlyContinue
               if ($t -and @($t.Actions)[0].Execute -eq $HoneyExe) { 1 } else { 0 }
           }
           Set = {
               param($value)
               if ($value -eq 1) { Register-HoneyTask; return }
               Unregister-ScheduledTask -TaskPath $HoneyTaskPath -TaskName $HoneyTaskName -Confirm:$false -ErrorAction SilentlyContinue
               try { $s = New-Object -ComObject Schedule.Service; $s.Connect(); $s.GetFolder('\').DeleteFolder($HoneyTaskPath.Trim('\'), 0) } catch { }
           } }
    )
    Steps       = @(
        @{ Text = (T 'Після застосування перевірте: DEADPIXEL → «Налаштування» → «Файли-пастки» → «Перевірити тривогу». Пастку відкриє Блокнот - має з''явитися попередження.' 'After applying, test it: DEADPIXEL → "Settings" → "Bait files" → "Test the alert". Notepad opens a bait - a warning should appear.') }
        (T 'Тривога означає, що якась програма шукала ваші паролі. Якщо це не ви і не ваш агент: завершіть процес, перевірте ПК повним скануванням Defender і змініть паролі та ключі - спершу пошту, банки й гаманці.' 'An alert means some program was looking for your passwords. If it was not you or your agent: end the process, run a full Defender scan and change passwords and keys - email, banks and wallets first.')
    )
}
