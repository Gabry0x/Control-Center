# Lavori su Kaggle

Aurora può mandare un lavoro pesante e **non privato** alla GPU gratuita del tuo account Kaggle (2 T4, circa 30 ore a
settimana). Non c'è un server né un tunnel: parte uno script privato, scarica un modello aperto (`qwen3.8:27b`), scrive il
risultato e si chiude. Ci vogliono diversi minuti.

## Preparazione (una volta)

1. Su Kaggle, nelle impostazioni dell'account, verifica il telefono (serve per GPU e internet).
2. Nella sezione API crea la chiave **Legacy**: scarica `kaggle.json`.
3. Metti il file in `%USERPROFILE%\.kaggle\` sul PC. Non condividerlo.

## Uso

«Fai su Kaggle: …». Per un documento: «manda a Kaggle il file X e riassumilo» (il file va trovato tra le cartelle della
ricerca file). Aurora chiede conferma ogni volta. Quando è pronto arriva la notifica; «com'è andato il lavoro Kaggle?»
lo legge. I risultati sono in `Documenti\Aurora\Kaggle`.

## Cosa esce dal PC

- La richiesta e il testo del file vanno a Kaggle, dentro uno script privato che il PC cancella a lavoro finito. Se il PC
  resta spento, lo script resta nel tuo account finché non lo riaccendi.
- Se il testo sembra contenere password, IBAN, documenti, dati di pagamento o sulla salute, non parte. È un controllo
  automatico: non riconosce tutto, quindi non mandare cose private.
- Ogni lavoro ha al massimo un'ora di GPU; massimo 2 lavori insieme e 200.000 caratteri di testo.
- L'uso resta soggetto alle regole di Kaggle (uso personale, legato al machine learning).
