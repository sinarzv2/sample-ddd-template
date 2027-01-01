$ErrorActionPreference = 'Stop'
$repository = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$files = git -c core.quotepath=false -C $repository ls-files --cached --others --exclude-standard
if ($LASTEXITCODE -ne 0) { throw 'Could not list repository files.' }

$rawAccess = '(?ix)
    \b(?:FromSql(?:Raw|Interpolated)?|SqlQuery(?:Raw)?|ExecuteSql(?:Raw|Interpolated|Command)?(?:Async)?|
         GetDbConnection|SetDbConnection|CreateCommand|Execute(?:Reader|Scalar|NonQuery)(?:Async)?)\s*[<(]
    | \b(?:IRawSqlCommandBuilder|DbProviderFactories|SqlBulkCopy)\b
    | \bnew\s+(?:[\w.]+\.)?(?:Sql(?:ite)?Connection|(?:Sql(?:ite)?|Db|OleDb|Odbc)Command)\b
    | \bCommandText\s*= (?!=)
    | \.\s*(?:DbConnection|Sql\s*\()
    | \busing\s+(?:static\s+)?Dapper\b | \bInclude\s*=\s*"Dapper\b
    | \bsqlcmd(?:[^\r\n]|\r?\n(?=[\t ]+-))*?\s-[qi]\b'
$statement = @'
(?imx)(?:^[\t ]*|["'`][\t ]*)\b(?:
    SELECT\s+(?:\d|\*|[@\[\w]+\s*(?:[.,(]|\s+FROM\b)) |
    INSERT\s+INTO\b | UPDATE\s+\S+\s+SET\b | DELETE\s+FROM\b | MERGE\s+INTO\b |
    (?:CREATE|ALTER|DROP|TRUNCATE)\s+(?:TABLE|DATABASE|INDEX|VIEW|SCHEMA|PROCEDURE|FUNCTION|TRIGGER)\b |
    SET\s+NOCOUNT\b | (?:GRANT|DENY|REVOKE)\s+\w+\s+ON\b)
'@
$schemaSql = '(?i)\b(?:HasDefaultValueSql|HasComputedColumnSql|HasCheckConstraint|HasFilter|ToSqlQuery)\s*\(|\b(?:defaultValueSql|computedColumnSql|filter)\s*:'
$sqlFence = '(?im)^[\t ]*```(?:sql|tsql)\b'
$defaults = '\.HasDefaultValueSql\("(?:GETDATE|NEWSEQUENTIALID)\(\)"\)'
$migrationMetadata = $defaults + '|defaultValueSql: "(?:GETDATE|NEWSEQUENTIALID)\(\)"|(?:\.HasFilter\(|filter: )"\[(?:NormalizedName|NormalizedUserName)\] IS NOT NULL"|(?:\.HasFilter\(|filter: )"\[ClaimType\] IS NOT NULL AND \[ClaimValue\] IS NOT NULL"'
$existingDefault = '^src/Infrastructure/Persistence/(?:ApplicationDbContext|Configuration/(?:(City|DiscountCoupon|Province)Configuration/\1Config|IdentityConfiguration/(?:User|UserClaim|Role|RoleClaim)Config))\.cs$'
$violations = foreach ($file in $files) {
    if ($file -eq '.github/scripts/check-ef-only.ps1') { continue }
    $path = Join-Path $repository $file
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { continue }
    if ($file -match '\.(?:sql|tsql|sqlproj)$') {
        "${file}: SQL file"
        continue
    }

    $source = [IO.File]::ReadAllText($path)
    if ($source.Contains([char]0)) { continue }
    if ($file -eq 'tests/Infrastructure.IntegrationTests/DiscountCouponPersistenceTests.cs') {
        # This assertion observes the command EF has already executed.
        $source = $source.Replace('command.CommandText.Contains("INSERT INTO [DiscountCoupons]", StringComparison.Ordinal)', '')
    }
    if ($file -eq 'tests/Architecture.Tests/ArchitectureTests.cs') {
        # The existing architecture test names the same forbidden APIs in its regex.
        $source = $source.Replace('@"\b(?:FromSql(?:Raw|Interpolated)?|SqlQuery(?:Raw)?|ExecuteSql(?:Raw|Interpolated)?(?:Async)?|GetDbConnection|CreateCommand|SqlConnection|SqlCommand|Dapper)\b"', '')
    }
    if ($file -match '^src/Infrastructure/Migrations/.*\.cs$') {
        $source = $source -replace $migrationMetadata, ''
    }
    if ($file -match $existingDefault) {
        $source = $source -replace $defaults, ''
    }

    foreach ($rule in @($rawAccess, $statement, $schemaSql, $sqlFence)) {
        foreach ($match in [regex]::Matches($source, $rule)) {
            $line = 1 + [regex]::Matches($source.Substring(0, $match.Index), "`n").Count
            "${file}:${line}: handwritten SQL or raw database access"
        }
    }
}

if ($violations) {
    $violations | Sort-Object -Unique | Write-Output
    exit 1
}
Write-Output 'EF-only database access check passed.'
