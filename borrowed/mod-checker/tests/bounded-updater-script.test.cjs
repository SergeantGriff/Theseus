const {test}=require('node:test'),assert=require('node:assert/strict');
const {readFileSync}=require('node:fs'),vm=require('node:vm'),path=require('node:path');
const input=process.env.SCANNER_TEST_PATH||path.join(__dirname,'../minecraft-mod-malware-checker.html');
const s=readFileSync(input,'utf8'),a=s.indexOf('function updaterScriptShape('),b=s.indexOf('function localUpdateInstallProof(',a);
const allow=vm.runInNewContext(s.slice(a,b)+';updaterScriptShape');
// Text fixtures only. They are parsed as data and are never passed to either shell.
const genericPowerShell=[
 "$PidToWait = @pid@","$Source = '@value@'","$Target = '@value@'","$VersionNumber = '@value@'","$LogPath = '@value@'",
 "Start-Sleep -Milliseconds 500","Copy-Item -LiteralPath $Source -Destination $TempTarget -Force",
 "Move-Item -LiteralPath $TempTarget -Destination $Target -Force","if (Test-Path -LiteralPath $Target) { Remove-Item -LiteralPath $Target -Force }",
 "Write-InstallLog 'Fixture started'","Write-InstallLog ('Installed version ' + $VersionNumber)","exit 0",
].join('\n');
test('only complete bounded updater script fragments qualify; unrecognized or mixed commands do not',()=>{
 assert.equal(allow(genericPowerShell,true),true);
 assert.equal(allow(genericPowerShell+'\nUnrecognized-Operation',true),false);
 assert.equal(allow(genericPowerShell.replace('$Source -Destination','$Source -LiteralPath'),true),false);
 assert.equal(allow(genericPowerShell.replace('Copy-Item','Unrecognized-Operation'),true),false);
});
