[Setup]
AppName=Maestrini Dev
AppVersion=1.0.0
DefaultDirName={autopf}\Maestrini Dev
DefaultGroupName=Maestrini Dev
OutputDir=installer_output
OutputBaseFilename=MaestriniDevSetup
Compression=lzma
SolidCompression=yes
ArchitecturesInstallIn64BitMode=x64
UninstallDisplayIcon={app}\Maestrini Dev.exe
SetupIconFile=assets\icon2.ico

[Tasks]
Name: "desktopicon"; Description: "Criar atalho na Área de Trabalho"; GroupDescription: "Atalhos adicionais:"; Flags: unchecked

[Files]
; Copia todos os arquivos da pasta gerada no dotnet publish
Source: "publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\Maestrini Dev"; Filename: "{app}\Maestrini Dev.exe"
Name: "{group}\Desinstalar Maestrini Dev"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Maestrini Dev"; Filename: "{app}\Maestrini Dev.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Maestrini Dev.exe"; Description: "Iniciar Maestrini Dev agora"; Flags: nowait postinstall skipifsilent
