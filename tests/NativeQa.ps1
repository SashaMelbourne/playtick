# Independent native tests. Run using ./tests/NativeQa.ps1 after WebView2 has been restored.
param([switch]$Benchmark)
$ErrorActionPreference='Stop'
Push-Location (Join-Path $PSScriptRoot '..')
try {
  $out=Join-Path '.build/native-qa' ([guid]::NewGuid().ToString('N'))
  New-Item -ItemType Directory -Force -Path $out | Out-Null
  $compiler="$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319/csc.exe"
  $params=@('/nologo','/utf8output','/optimize+','/platform:x64','/codepage:65001','/target:exe',
    '/main:Playtick.NativeQa',"/out:$out/NativeQa.exe",'/win32icon:tools/brand.ico',
    '/r:System.Web.Extensions.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.IO.Compression.dll',
    '/res:tools/brand-tray.ico,tray','/res:tools/brand-tray-dark.ico,tray-dark',
    '/res:src/non-games.txt,software','/res:src/steam-names.gz,names','/res:tools/brand.ico,icon',
    '/res:src/catalog.txt,catalog','/res:ui/fonts/jb-bold.ttf,ui/fonts/jb-bold.ttf',
    '/res:ui/fonts/jb-medium.ttf,ui/fonts/jb-medium.ttf')
  $file=".build/webview/lib/net462/Microsoft.Web.WebView2.Core.dll"
  $params+="/r:$file"
  Copy-Item -LiteralPath $file -Destination $out
  & $compiler @params 'src\*.cs' 'tests\NativeQa.cs' 'tests\XboxQa.cs'
  if ($LASTEXITCODE) {throw 'Native QA did not compile'}
  # Store files live alongside this test binary. No external database, game or network needed.
  @'
const fs = require('node:fs');
const path = require('node:path');
const {DatabaseSync} = require('node:sqlite');
const base=path.resolve(process.argv[2]);
const db = new DatabaseSync(path.join(base,'galaxy-fixture.db'));
db.exec(`
  CREATE TABLE GameTimes (releaseKey TEXT, minutesInGame INTEGER);
  CREATE TABLE GamePieces (releaseKey TEXT, gamePieceTypeId INTEGER, value TEXT);
  CREATE TABLE GamePieceTypes (id INTEGER, type TEXT);
  INSERT INTO GamePieceTypes VALUES (1,'title'),(2,'originalTitle'),(3,'description');
`);
const putTime=db.prepare('INSERT INTO GameTimes VALUES (?,?)');
const putPiece=db.prepare('INSERT INTO GamePieces VALUES (?,?,?)');
for (const [key,minutes,title] of [
  ['steam_812123',120,'Test: Galaxy +'], ['epic_azure',50,'Test Galaxy +'],
  ['gog_123',45,'TEST Galaxy +'], ['uplay_abyss',10,'Test Galaxy +'],
  ['origin_789',5,'Test Galaxy +'], ['xboxone_884',7,'Test Galaxy +'],
  ['battlenet_259',2,'Test Galaxy +'], ['gog_222',5,'Test Galaxy + II'],
  ['steam_431960',120,'Wallpaper Engine'], ['steam_228980',10,'Steamworks Common Redistributables'],
  ['invalid_111',100,'Not imported'], ['steam_666',0,'Nothing']
]) {
  putTime.run(key,minutes);
  putPiece.run(key,1,JSON.stringify({title:'Localized '+title}));
  putPiece.run(key,2,JSON.stringify({originalTitle:title}));
  putPiece.run(key,3,'Ignore me');
}
putTime.run('gog_123',40);
putTime.run('gog_900',2);putPiece.run('gog_900',1,JSON.stringify("Just a string"));
putTime.run('gog_999',1);putPiece.run('gog_999',1,'{');
db.close();
function xboxFixture(name, accounts) {
  const cache=new DatabaseSync(path.join(base,name+'.db'));
  cache.exec('CREATE TABLE AsyncCache(scope TEXT,scopeVersion INTEGER,key TEXT,value TEXT,PRIMARY KEY(scope,scopeVersion,key))');
  const put=cache.prepare('INSERT INTO AsyncCache VALUES (?,?,?,?)');
  for(const uid of accounts){
    put.run('user_profile',1,uid,'{}');
    const row=(k,id,obj,v=1)=>put.run('achievements',v,k+'_'+uid+'_'+id,JSON.stringify(obj));
    const stat=(value,xuid=uid)=>({name:'MinutesPlayed',xuid,value});
    row('titleInfo',20,{titleId:'20',name:'Call of Duty®'});
    row('userStats',20,[stat('150'),stat(100),stat(5000,'7'),{xuid:uid,name:'Kills',value:9000}]);
    row('achievements',21,[{title:{id:'21',name:'Test game'}}]);
    row('userStats',21,[stat(45)]);
    row('titleInfo',22,{titleId:'22',name:'Unplayed'});
    row('userStats',22,[stat('0'),stat(-1),stat(4000000000000),stat('1:02')]);
    row('titleInfo',23,{titleId:'88',name:'Bad join'});
    row('userStats',23,[stat(300)]);
    row('userStats',24,[stat(410)]);
    put.run('achievements',1,'userStats_'+uid+'_25','[{');
    row('titleInfo',26,{titleId:'26',name:'No time available'});
    // Data in another version of the cache must not be added to this one.
    row('titleInfo',20,{titleId:'20',name:'Call of Duty®'},2);
    row('userStats',20,[stat('120')],2);
  }
  cache.close();
}
xboxFixture('xbox',['111']);
xboxFixture('xbox-other',['222']);
xboxFixture('xbox-both',['111','222']);
xboxFixture('xbox-empty',[]);
const epic=path.join(base,'epic');
const key='a'.repeat(32),foreign='b'.repeat(32);
const save=(dir,file,obj)=>fs.writeFileSync(path.join(dir,file),JSON.stringify(obj));
for(const id of [key,foreign]){
  let dir=path.join(epic,'cache','prod','account',id);
  fs.mkdirSync(dir,{recursive:true});
  const library=['Azure','UE_5','dlc','foreign','missing','escape','retired'];
  save(dir,'library-cache.json',{items:library.map((appName,i)=>({
    appId:{appName},recordType:i===2?'DLC':'APPLICATION',relationshipId:'id'+i,
    title:i===0?'Test Galaxy +':appName
  }))});
  save(dir,'playtime-cache.json',{items:library.slice(0,5).map((artifactId,i)=>({
    artifactId:i===4?'unlisted':artifactId,accountId:i===3?foreign:id,
    totalTime:id===key?3600:8888
  }))});
  const when=id===key?1000000:2000000;
  fs.utimesSync(path.join(dir,'playtime-cache.json'),when,when);
}
save(epic,'last-played.json',{[key]:{id0:'2025-01-01T00:00:00Z'}});
const items = [['Azure',true,'game.exe'],['escape',true,'../other.exe'],
  ['retired',true,'game.exe'], ['retired',false,'game.exe']].map(([artifactId,complete,launchExecutable])=>{
  const dir=path.join(epic,'games',artifactId);fs.mkdirSync(dir,{recursive:true});
  fs.writeFileSync(path.join(dir,'game.exe'),'not executable');
  return JSON.stringify({artifactId,dir,complete,launchExecutable});
});
fs.writeFileSync(path.join(epic,'installations.jsonl'),items.join('\n')+'\n{"truncated":');
'@ | node --no-warnings - $out
  if ($LASTEXITCODE) {throw 'Failed to prepare store fixtures'}
  if ($Benchmark) { & "$out/NativeQa.exe" --benchmark }
  else { & "$out/NativeQa.exe" }
  if ($LASTEXITCODE) {throw 'Native QA failed'}
} finally { Pop-Location }
