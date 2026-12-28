# Aurora e il browser

Aurora può fare un compito dentro un sito: «cerca su Amazon un mouse sotto i 30 euro», «guarda gli orari sul sito della
biblioteca», «compila il modulo di contatto su esempio.it». Usa Chrome (o Edge, se Chrome manca) già installato sul PC, in una finestra
visibile con un profilo separato (`browser-profile` nella cartella dati dell'agent). Non serve installare nulla.
La finestra resta aperta finché non la chiudi. Le ricerche sui negozi e sui siti di prenotazione passano sempre da qui.

## Se un sito non si vede

Alcuni siti mostrano poco o niente a un browser comandato da un programma. In quel caso Aurora chiede se aprire la
ricerca nel browser del tuo computer (quello predefinito): rispondi «sì». Su Amazon, Temu, eBay, AliExpress, Zalando,
MediaWorld e Subito si apre la ricerca del negozio stesso; altrove la pagina a cui era arrivata. Lì la guardi tu; Aurora non può leggerla né
cliccare.

## Nel tuo browser

Di base Aurora usa il suo. Se dici «nel mio browser» (o «nel Chrome del computer») apre subito la ricerca nel browser
predefinito del tuo PC, dentro il negozio se lo nomini, senza aprire il suo. Lì non può leggere né cliccare. Dal server
il PC deve essere acceso.

## Accedere a un sito

Di' «accedi a mano a Temu» (o solo «accedi a mano»). Si apre una finestra normale con il profilo di Aurora, che nessun
programma comanda: fai tu l'accesso, anche con Google, poi chiudila. Nella finestra che Aurora comanda Google rifiuta
l'accesso («This browser or app may not be secure»), quindi accedi sempre da quella a mano. Finché è aperta Aurora non
può usare il browser. Sul server Linux la finestra si apre sul server e la vedi dal vivo sul PC; se chiedi un compito
mentre è ancora aperta, Aurora la chiude.

## Cosa chiede e cosa non fa

| Situazione | Cosa succede |
|---|---|
| Invio di un modulo, pulsanti come «Invia», «Prenota», «Elimina», o un pulsante dopo aver scritto | chiede conferma sul telefono (tasto o voce); senza risposta in 2 minuti non fa nulla |
| Apertura di un sito nuovo che non hai nominato, dopo aver letto una pagina | chiede conferma |
| «Aggiungi al carrello», se non ha scritto nulla nel sito | lo preme senza chiedere: non invia e non spende |
| Password, numeri di carta, codici, documenti | non li scrive: lo fai tu nella finestra |
| Pagamento o conferma dell'ordine | non lo preme mai |
| Captcha | non lo risolve: lo fai tu, poi dici «fatto» |

Le regole stanno nel codice dell'agent, non nelle istruzioni al modello. Indirizzi del PC e della rete di casa,
scaricamenti, finestre a comparsa e invii non approvati sono bloccati. Durante il compito il modello ha solo i comandi
del browser, e la risposta finale va a te ma non alla chat, che può usare email e file.

## Se si blocca

Aurora annota il meglio che trova mentre naviga. Se finiscono i passi (25) o il tempo (12 minuti), se il modello non
risponde dopo tre tentativi o se la finestra si chiude due volte, la risposta è quella, non un semplice errore. Una pagina
che dà errore o una mossa ripetuta le fanno provare un'altra strada. «Ferma» invece ferma subito. Se Chrome ed Edge non
partono proprio, lo dice: non c'è nessun risultato da dare.

## Cosa vedi sul telefono

Mentre lavora, il telefono mostra la pagina e i passi fatti, con «Ferma». Prima di un invio chiede «Lo invio?», per un
controllo umano «Serve il tuo aiuto», e alla fine la risposta. Funziona in verticale e in orizzontale, su telefono e
tablet. I passi e la risposta compaiono solo sul telefono che ha fatto la richiesta.

Nessuna regola riconosce ogni pulsante di ogni sito: guarda la finestra quando Aurora compila qualcosa di importante.
Il testo delle pagine e la tua richiesta vanno al modello online, come il resto della chat.

## Sicurezza

- Il profilo è separato da quello normale: parte senza accessi, password o carte. Entri solo nei siti che vuoi, una volta.
- Aurora comanda il browser con un canale privato (pipe) aperto all'avvio: non c'è nessuna porta di rete, quindi né
  altri dispositivi né altri programmi possono collegarsi.
- Cosa resta a rischio: chi controlla il telefono abbinato può chiedere ad Aurora di agire nei siti in cui sei entrato
  e approvare la conferma; un programma malevolo già sul PC con il tuo utente può leggere il profilo, come quello di
  qualsiasi browser; una pagina può ingannare il modello, o chiamare un pulsante in modo da non farlo riconoscere.
  Nei siti con soldi o dati importanti, entra solo se serve.
- La finestra lasciata aperta si chiude quando l'agent si riavvia.

## Token

Ogni passo manda solo l'ultima pagina letta, ridotta a testo breve e pulsanti numerati (circa 2.000 token al massimo).
Un compito tipico usa circa 5-10 passi; il limite è 25. È una stima, da controllare sui siti veri.
