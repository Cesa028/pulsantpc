# Protocollo, versione 1

WebSocket su TLS (`wss://<ip>:47810/ws`; se la porta è occupata, le nove successive). Messaggi JSON di testo con il campo `t`. I dati binari sono in base64. Massimo 8 KB dal telefono al PC.

Il PC accetta solo indirizzi IPv4 privati della propria sottorete, su schede di rete fisiche. Rifiuta le richieste con l'header `Origin`, cioè quelle dei browser. Si annuncia via mDNS come `_pulsantpc._tcp` con `id` e `v`.

## Accesso

1. PC: `hello {v, hostId, name, nonce}`
2. Telefono, uno tra:
   - `auth {deviceId, sig}`
   - `pair.qr {name, publicKey, token, sig}`
   - `pair.begin {name, publicKey, sig}`
3. PC: `pair.ok {deviceId}` se è un abbinamento, poi `session.ready {name, features}`; oppure `auth.failed {reason}`.

`publicKey` è P-256 in formato SPKI, `sig` è ECDSA SHA-256 in formato DER. Ogni parte firmata o sottoposta a hash è preceduta dalla sua lunghezza in 2 byte:

| Uso | Parti |
|---|---|
| `auth` | `PulsantPC-auth-v1`, hostId, impronta, nonce |
| `pair.*` | `PulsantPC-pair-v1`, impronta, nonce, token (vuoto con `pair.begin`) |
| impegno | `PulsantPC-commit-v1`, nonce del PC |
| codice | `PulsantPC-code-v1`, impronta, publicKey, nonce del telefono, nonce del PC |

L'impronta è lo SHA-256 del certificato TLS del PC. Il telefono la riceve dal QR e da quel momento accetta solo quel certificato.

**Codice a 6 cifre:** `pair.commit {commit}` → `pair.nonce {nonce}` → `pair.reveal {nonce}`. Entrambi mostrano i primi 6 byte dell'hash modulo 1.000.000. Conferma sul PC (`pair.accepted`) e sul telefono (`pair.confirm`), poi `pair.ok`.

Gli abbinamenti sono possibili solo con la schermata "Collega un telefono" aperta. Il codice del QR vale una volta, per 2 minuti.

## Dopo l'accesso

| Direzione | Messaggi |
|---|---|
| Telefono → PC | `volume.set {id, value 0..1}`, `mute.set {id, muted}`, `media.play {id}`, `media.pause {id}`, `media.next {id}`, `media.previous {id}`, `sound.play {id}`, `sound.stop {id}`, `sound.stopAll`, `sound.volume {value 0..1}` |
| PC → telefono | `volume.state {master, apps[]}`, `icon {id, png}`, `media.state {players[]}`, `art {id, jpeg}`, `sound.board {pages[{id, name, sounds[{id, name}]}]}`, `sound.now {volume, playing[], noOutput}`, `error {reason}` |

`features` dice cosa sa fare il PC: `volume`, dalla 0.4.0 `media` e dalla 0.5.0 `sounds`. Un telefono non manda comandi `media.*` o `sound.*` a un PC che non li elenca.

Per i suoni il telefono manda solo l'identificativo di un suono già presente nella soundboard: uno sconosciuto non fa nulla. File, uscite e microfono si scelgono soltanto dal PC.

Ogni voce di `players` è `{id, app, title, artist, playing, canToggle, canPrevious, canNext, art}`. `art` è l'identificativo della copertina, inviata a parte con `art` quando compare: JPEG, lato massimo 480 pixel. Il telefono la scarta quando non è più in elenco e il PC la rimanda se torna.

Gli `id` sono opachi e li decide il PC. Un messaggio fuori elenco o fuori forma, oppure più di 120 messaggi al secondo, chiude la connessione.
