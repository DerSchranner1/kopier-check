<div align="center">

<img src="logo.svg" width="112" height="112" alt="Logo Kopier-Check">

# Kopier-Check

</div>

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

### Aufbau des Fensters

1. **Ergebnis-Karte** – großes Symbol, Klartext („Kopiert – aber langsam“) und darunter der Ablauf
   **Tastatur → Programm → Zwischenablage**. Der Punkt, der rot/orange wird, ist der Schuldige.
2. **Tasten-Spur** – die letzten Tasten als kleine Tastenkappen. `Strg + C` = gleichzeitig gehalten,
   `Strg › C` = nacheinander (zu früh losgelassen), rot umrandet = Taste hat doppelt ausgelöst (prellt).
   Liegt **nur im Arbeitsspeicher** und ist nach 8 Sekunden weg.
3. **Verlauf** – farbige Einträge mit Uhrzeit, Programm, Dauer und der Tastenfolge dazu.
4. **Notizen** – ganz normaler Notizzettel.

⚙ oben rechts (oder Rechtsklick): Immer vorne, Kompaktansicht (auch per Doppelklick auf die Karte),
Tasten-Spur, Textvorschau, Fehlgriffe, Ton bei Problemen, Leuchtdauer, Erklärung.

## Datenschutz

- **Kein Netzwerk.** Das Programm enthält keinen einzigen Netzwerkaufruf.
- Die Tasten-Spur hält die letzten Tasten nur im Arbeitsspeicher (max. 10 s / 80 Tasten),
  wird nie auf die Platte geschrieben und lässt sich im ⚙-Menü abschalten.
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
