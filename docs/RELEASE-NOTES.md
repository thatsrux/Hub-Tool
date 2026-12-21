Hub Tool 0.7.0 aggiunge un mixer Core Audio leggero pensato per sostituire Wave Link nel caso d’uso Discord senza duplicare la voce.

- Selezione del microfono fisico e dell’uscita cuffie, con volume, mute e meter live.
- Volume/mute per applicazione usando le sessioni audio Windows già esistenti.
- Percorsi espliciti: app verso uscita/condivisione, Fifine soltanto verso l’ingresso Discord.
- Monitoraggio locale del microfono disattivato e nessun flusso di cattura/riproduzione creato da Hub.
- Persistenza di endpoint e sorgenti dopo riavvio o riconnessione.
- Esclusione degli endpoint virtuali dalla configurazione sicura e avviso se Wave Link è ancora in esecuzione.
- `HubTool.exe` autonomo resta nella cartella principale e non richiede .NET installato.

Build, 37 controlli automatici, 46 controlli hardware e rendering UI completati. La prova finale con uno spettatore Discord resta manuale. L'EXE non è firmato Authenticode; i checksum SHA-256 sono inclusi.
