# PulsantPC

Trasforma il telefono Android in una pulsantiera per il PC Windows, sulla rete di casa.

**[Sito e download](https://cesa028.github.io/pulsantpc/)**

![PulsantPC su Windows](sito/img/pc.webp)

Volume di ogni programma, musica e soundboard, anche su Discord. Il telefono può chiedere solo le azioni previste, mai comandi liberi.

## Nel progetto

- `host/`: programma Windows (C#, .NET 10, WPF)
- `android/`: app (Kotlin, Jetpack Compose)
- `docs/`: [protocollo](docs/protocollo.md) e colori del design
- `installer/`: installer Windows (Inno Setup), con VB-CABLE incluso senza modifiche
- `sito/`: pagina con i download

Compilare (la versione firmata richiede la chiave dell'autore):

```powershell
dotnet test host/PulsantPC.slnx
python installer/build.py
cd android; .\gradlew testDebugUnitTest assembleRelease
```

VB-CABLE è un programma di VB-Audio (www.vb-cable.com). È donationware: ogni contributo è benvenuto.

Licenza MIT, © 2026 Cesa028.
