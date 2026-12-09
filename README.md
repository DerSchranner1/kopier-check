# Kopier-Check

Kleiner Notizzettel für Windows, der aufleuchtet, wenn kopiert wurde – damit man sieht,
ob **Strg+C wirklich angekommen ist** oder ob man danebengegriffen hat, die Tastatur
gesponnen hat oder das Programm gehangen ist.

## Download

**[KopierCheck.exe (aktuell)](../../releases/download/aktuell/KopierCheck.exe)** – herunterladen, doppelklicken, fertig.
Keine Installation, braucht nur das .NET Framework 4.8, das in Windows 10/11 schon drin ist.

Beim ersten Start meckert Windows SmartScreen evtl. („Unbekannter Herausgeber“), weil die EXE
nicht signiert ist → *Weitere Informationen* → *Trotzdem ausführen*.

## Was die Farben bedeuten

| Farbe | Bedeutung | Was es heißt |
|---|---|---|
| 🟡 Gelb (kurz) | Strg+C erkannt, warte … | Tastendruck ist angekommen |
| 🟢 Grün | Kopiert, z. B. „35 ms nach Strg+C“ | Alles gut |
| 🟠 Orange | Kopiert, aber langsam (> 0,4 s) oder „kam doch noch“ | Das **Programm** hat gehangen |
| 🔴 Rot | Strg+C kam an, aber nach 2,5 s nichts in der Zwischenablage | Programm hat nicht kopiert (nichts markiert, hängt, blockiert) |
| 🔵 Blau | Kopiert ohne Tastenkürzel | Maus/Kontextmenü oder ein anderes Programm |
| 🟣 Lila | Knapp daneben | Strg zu früh losgelassen, oder nur Strg getippt |
| *nichts* | Kein Aufleuchten | Der Tastendruck kam **nie an** → Finger/Tastatur |

Unten zählt eine Zeile mit, oben drüber steht ein kleines Protokoll mit Uhrzeit, Programm und Art
des Inhalts (Text / Bild / Dateien). Mit „Textvorschau“ siehst du zusätzlich die ersten 40 Zeichen.

## Datenschutz

- **Kein Netzwerk.** Das Programm enthält keinen einzigen Netzwerkaufruf.
- Die Tastatur wird nur auf Strg+C / Strg+X / Strg+Einfg (und „Strg ohne C“) geprüft.
  Alle anderen Tasten werden sofort ignoriert, nichts wird gespeichert.
- Der Inhalt der Zwischenablage wird standardmäßig **nicht** gelesen, nur die Art (Text/Bild/…).
- Gespeichert wird nur deine Notiz und die Fenstereinstellungen, lokal unter
  `%APPDATA%\KopierCheck\`.

## Hinweise

- Programme, die **als Administrator** laufen, kann Kopier-Check nur sehen, wenn es selbst als
  Administrator gestartet wird (Windows-Sicherheitsregel).
- „Fehlgriffe“ (lila) kann bei Strg+Mausklick auch mal anschlagen – lässt sich unten abschalten.
- Manche Virenscanner schauen bei Programmen mit Tastatur-Hook genauer hin.

## Selbst bauen

```
dotnet build src/KopierCheck.csproj -c Release -o out
```

Jeder Push auf `main` baut die EXE per GitHub Actions neu und aktualisiert das Release „aktuell“.
