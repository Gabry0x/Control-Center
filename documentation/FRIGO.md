# Frigo: le scadenze del cibo

Aurora tiene la lista di cosa c'è in frigo e di quando scade, ti dice cosa scade prima e ti avvisa sul telefono.

## Aggiungere una confezione

Nell'app: **Aurora OS → Frigo → Scansiona confezione**, oppure nella schermata di Aurora il pulsante col **frigorifero**
in alto (non è la fotocamera generica), oppure dillo ad Aurora: «scansiona una confezione», «aggiungi una scadenza».
La prima volta l'app chiede il permesso della fotocamera.

1. Inquadra il **codice a barre**: l'app chiede al PC il nome del prodotto (da [Open Food Facts](https://world.openfoodfacts.org),
   database libero e gratuito; parte solo il numero del codice a barre). Se non lo trova, scrivi tu il nome.
2. Gira la confezione e inquadra la **data di scadenza**: la fotocamera legge in continuo e si ferma da sola quando
   legge la stessa data due volte di fila (così una cifra sfocata non passa).

L'ordine non conta: puoi inquadrare prima la data. Se la confezione non ha codice a barre tocca «Non ha codice a barre»;
se la data è stampata male tocca «Scrivila a mano» (es. `28/12/2026`, `28/12/26` o `28/12`). Prima di salvare controlli
nome, data e tipo: **da consumarsi entro** (scadenza vera) o **preferibilmente entro** (TMC: dopo la data di solito è
ancora buono). Le date con solo mese e anno (`03/2027`) valgono fino all'ultimo giorno del mese.

La lettura avviene **sul telefono** con Google ML Kit (modelli dentro l'app, funziona anche offline): nessuna AI,
nessun token, nessuna foto inviata. Riconosce `12/03/2027`, `12.03.27`, `12 MAR 2027`, `12MAR27`, `03/2027`,
`2027-03-12`, «da consumarsi entro», «preferibilmente entro», «TMC», «EXP», e scarta le date di produzione e i lotti.

Si può anche aggiungere a mano («A mano») o a voce: «Aurora, ho messo in frigo la mozzarella, scade il 28».

## Chiedere ad Aurora

| Dici | Aurora |
|---|---|
| «cosa scade prima?», «cosa c'è nel frigo?» | elenca dal primo che scade (prima quello che è già scaduto) |
| «cosa sta per scadere?», «cosa scade oggi?» | solo quello che scade a breve |
| «ho finito il latte», «le uova sono finite», «ho buttato lo yogurt», «togli la ricotta dal frigo» | lo toglie dalla lista |

Queste frasi le capisce il PC da solo, senza modello AI (risposta immediata, zero token). Con due confezioni dello
stesso cibo toglie quella che scade prima e ti dice quando scade l'altra. Se dici «ho finito il …» e nel frigo non c'è
niente con quel nome, la frase passa ad Aurora normale (potresti parlare d'altro).

Nell'app ogni cibo ha il pulsante **Finito**; toccandolo puoi anche cambiare nome, data o tipo.

## Notifica

Una volta al giorno (alle **09:00**, si cambia in **Impostazioni → Notifiche → Scadenze del frigo**) arriva una notifica
con cosa scade oggi, domani o entro 2 giorni (scegli 0, 1, 2, 3 o 5) e con cosa è già scaduto. Non arriva nell'orario di
silenzio e serve il PC acceso (se lo accendi più tardi, arriva appena acceso, fino a sera). Serve Firebase configurato,
vedi [NOTIFICHE.md](NOTIFICHE.md).

## Dove stanno i dati

La lista è in `frigo/frigo.json` nella cartella della memoria di Aurora (quindi anche su Google Drive, se la memoria è
lì), con i backup giornalieri. I nomi già trovati per codice a barre restano nella cartella dati dell'agent
(`fridge/products.json`) così la stessa confezione non si cerca due volte. L'agent non carica nessun modello per il frigo:
la RAM resta quella di prima.
