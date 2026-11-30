param([string]$out)
# Builds PMWT's built-in movement list (src/TickScope.Core/Data/movements.csv): commonly cited modern values, Omega
# co-axial calibers, tuning forks, and forum-compiled Soviet and pocket-watch values. First entry wins.
$rows = New-Object System.Collections.Generic.List[object]
$seen = @{}
function Add-Row($man, $cal, $bph, $la, $notes, $jewels = '') {
    $man = $man.Trim(); $cal = ($cal -replace '\s+', ' ').Trim()
    if ($cal -eq '' -or $la -eq '' -or $null -eq $la) { return }
    $key = ("$man|$cal").ToLowerInvariant()
    if ($seen.ContainsKey($key)) {
        # A later duplicate may know the beat rate the first one lacked.
        $existing = $seen[$key]
        if ($existing.Bph -eq '' -and $bph -ne '' -and $existing.LiftAngle -eq $la) { $existing.Bph = $bph }
        return
    }
    $row = [pscustomobject]@{ Manufacturer = $man; Caliber = $cal; Bph = $bph; LiftAngle = $la; Jewels = $jewels; Notes = ($notes -replace ';', ',') }
    $seen[$key] = $row
    $rows.Add($row)
}

$verify = 'Commonly cited value; verify against manufacturer data.'
$curated = @(
    @('ETA', '2824-2', 28800, 51, '', 25), @('ETA', '2834-2', 28800, 51, '', 25), @('ETA', '2836-2', 28800, 51, '', 25),
    @('ETA', '2801-2', 28800, 51, 'Hand-wound.', 17), @('ETA', '2892-A2', 28800, 50, '', 21),
    @('ETA', 'Valjoux 7750', 28800, 50, 'Chronograph.', 25), @('Sellita', 'SW200-1', 28800, 51, '', 26),
    @('Sellita', 'SW300-1', 28800, 50, '', 25), @('Sellita', 'SW500', 28800, 50, 'Chronograph.', 25),
    @('Seiko', 'NH35 / NH36', 21600, 53, '', 24), @('Seiko', '4R35 / 4R36', 21600, 53, '', 23),
    @('Seiko', '7S26 / 7S36', 21600, 53, '', 21), @('Seiko', '6R15 / 6R35', 21600, 53, '', 23),
    @('Miyota', '8215', 21600, 52, '', 21), @('Miyota', '9015', 28800, 52, '', 24),
    @('Rolex', '3135', 28800, 52, '', 31), @('Rolex', '3035', 28800, 52, '', 27), @('Rolex', '1570', 19800, 52, '', 26),
    @('Rolex', '1520', 19800, 52, '', 26), @('Omega', '1120', 28800, 50, 'ETA 2892 based.', 23)
)
foreach ($c in $curated) { Add-Row $c[0] $c[1] "$($c[2])" "$($c[3])" ((($c[4] + ' ' + $verify).Trim())) "$($c[5])" }

# Christopher Ward's own calibers: no published lift angle, so the usual value for a Swiss lever 4 Hz movement.
$cwNote = 'No published lift angle: 51 is an estimate for a Swiss lever 4 Hz movement, verify.'
Add-Row 'Christopher Ward' 'CW-001 (SH21)' '28800' '51' "Twin-barrel, 120 h power reserve. $cwNote" '31'
Add-Row 'Christopher Ward' 'CW-002' '28800' '51' "True GMT, built on the CW-001 (SH21). $cwNote"

# Omega co-axial calibers. Lift angles: Ranfft (8500), vintagemasters.eu Omega table (2500), and
# watchmaker "Archer" on omegaforums.net (all 8xxx 38 except 8806/8807 at 36; 9900 and 8906 38).
# Beat rates: Ranfft (8500 family 25,200), calibercorner.com (9900 28,800), 2500 28,800 until the
# 2500C (then 25,200). Others are left blank (auto-detect) rather than guessed.
$coaxNote = 'Co-axial escapement: amplitude readings on an ordinary timegrapher (PMWT included) are not reliable even with the right lift angle; rate and beat error are fine.'
$omega = @(
    @('2500 / 2500A / 2500B', '28800', 38, ''), @('2500C / 2500D', '25200', 38, ''),
    @('8400', '25200', 38, 'No-date 8500.'), @('8500', '25200', 38, ''), @('8501', '25200', 38, ''),
    @('8605', '', 38, 'GMT.'), @('8800', '25200', 38, 'Master Chronometer.'),
    @('8806', '', 36, 'Master Chronometer.'), @('8807', '', 36, 'Master Chronometer.'),
    @('8900', '25200', 38, 'Master Chronometer.'), @('8906', '', 38, 'Master Chronometer.'),
    @('9300 / 9301', '', 38, 'Chronograph.'), @('9900', '28800', 38, 'Master Chronometer chronograph.'),
    @('9901', '', 38, 'Master Chronometer chronograph.'), @('9920', '', 38, 'Master Chronometer chronograph.'),
    @('3861', '', 36, 'Moonwatch Master Chronometer. Disputed: 36 is quoted on forums but unconfirmed, and others suggest 50 (Lemania 1873 based). Check with a reading at both.')
)
foreach ($o in $omega) { Add-Row 'Omega' $o[0] $o[1] "$($o[2])" (($o[3] + ' ' + $coaxNote + ' Sources: Ranfft, omegaforums.net, calibercorner.com.').Trim()) }

# Tuning-fork movements, stored at two beats per vibration (360 Hz = 2,592,000 bph). They have no balance and so
# no lift angle; 52 is only a placeholder the analysis never uses. Frequencies: Bulova Accutron 214 and 218 at
# 360 Hz, ESA 9162/9164 ("Mosaba", also used by Omega f300, Longines Ultronic, Tissot and others) at 300 Hz.
$forkNote = 'Tuning fork: rate only (no balance, so no beat error or amplitude), the lift angle is not used.'
$forks = @(
    @('Bulova Accutron', '214', 360, 'The original Accutron (1960).'),
    @('Bulova Accutron', '218', 360, 'Second-generation Accutron (from 1965), including date and day-date versions.'),
    @('ESA', '9162', 300, '"Mosaba" tuning-fork movement, used by many Swiss brands.'),
    @('ESA', '9164', 300, 'Day-date version of the 9162.'),
    @('Omega', '1220 (f300)', 300, 'Constellation / Seamaster f300 Hz, ESA 9162 based, verify the caliber number.'),
    @('Omega', '1250 (f300)', 300, 'f300 Hz, ESA 9162 based, verify the caliber number.'),
    @('Omega', '1260 (f300)', 300, 'f300 Hz day-date, ESA 9164 based, verify the caliber number.')
)
foreach ($f in $forks) { Add-Row $f[0] $f[1] "$($f[2] * 7200)" '52' (($f[3] + ' ' + $forkNote).Trim()) }

# Soviet calibers from the WatchUSeek thread "Timegraphers - Russian watch lift angles" (compiled
# by members 2011-2020).
$russianNote = 'Forum-compiled value (WatchUSeek thread on Russian lift angles); verify. Use Auto-detect for the beat rate.'
$russian = @(
    @('Chaika', '13xx', 46, ''), @('Luch', '18xx', 46, ''), @('Luch', '22xx', 49, ''),
    @('Molnija', '36xx', 42, 'One forum post gives 52 for the 3602.'), @('Pobeda', 'K26', 42, ''),
    @('Poljot', '2609', 51, ''), @('Poljot', '2612', 49, ''), @('Poljot', '2614', 51, ''),
    @('Poljot', '3017', 48, ''), @('Poljot', '3133', 51, ''), @('Poljot (Kirovskie)', '2409', 49, ''),
    @('Raketa', '26xx', 42, ''), @('Slava', '16xx', 49, ''), @('Slava', '24xx', 49, ''),
    @('Slava', '5498', 47, ''), @('Vostok', '22xx', 46, ''), @('Vostok', '24xx', 42, ''),
    @('Vostok', '28xx', 44, 'Also quoted as 46 for the 2809.'), @('Zarja', '15xx', 43.33, ''),
    @('Zarja', '16xx', 44.3, ''), @('Zarja', '20xx', 44.3, '')
)
foreach ($r in $russian) { Add-Row $r[0] $r[1] '' "$($r[2])" (($r[3] + ' ' + $russianNote).Trim()) }

$pocket = @(
    @('Illinois (Ball)', '12 size', 45), @('Elgin', '12 size', 55), @('Elgin', '18 size', 49), @('Elgin', '590 16 size 21J', 48),
    @('Elgin', 'G.M. Wheeler 16 size', 52), @('Elgin', '6 size', 62), @('Hamilton', '12 size (pocket)', 48), @('Hamilton', '912 12 size', 38),
    @('Hamilton', '940 16 size', 60), @('Hamilton', '992 16 size', 48), @('Hamilton', '992B', 51.5), @('Hamilton', '992E', 42),
    @('Louis Audemars', 'pocket', 44), @('Hampden', '3/0', 52), @('Illinois', '12 size', 45), @('Illinois', '305 16 size', 48),
    @('Illinois', '6 size', 62), @('A. Lange & Söhne', 'pocket (vintage)', 40), @('Longines', 'pocket (vintage)', 35),
    @('Waltham', '18 size', 38.5), @('Waltham', '1888 16 size', 60), @('Waltham', '645 16 size 21J', 42),
    @('Waltham', 'Crescent Street', 45), @('Waltham', 'Riverside 16 size', 44)
)
foreach ($p in $pocket) {
    Add-Row $p[0] $p[1] '' "$($p[2])" 'Pocket watch. Forum-compiled value (watchrepairtalk.com); lift angles vary within a size, so verify. Use Auto-detect for the beat rate.'
}

# Write with ';' separators, no quotes needed (notes contain no ';').
$lines = @('Manufacturer;Caliber;Bph;LiftAngle;Jewels;Notes')
$lines += $rows | ForEach-Object { "{0};{1};{2};{3};{4};{5}" -f $_.Manufacturer, $_.Caliber, $_.Bph, $_.LiftAngle, $_.Jewels, $_.Notes }
[IO.File]::WriteAllLines($out, $lines, (New-Object Text.UTF8Encoding($false)))
"written $($rows.Count) movements"
"with beat rate: $(($rows | ? Bph -ne '').Count)"
"manufacturers: $(($rows | Group-Object Manufacturer).Count)"
