package com.pcc.core.dashboard

import kotlinx.serialization.Serializable

/** Per-widget options a user can change from the widget's settings. */
enum class WidgetOption(val label: String, val detail: String) {
    SPARKLINE("Mostra grafico", "Andamento degli ultimi minuti"),
    TEMPERATURE("Mostra temperatura", "Richiede LibreHardwareMonitor sul PC"),
}

/** What the library shows for a widget, and the sizes the grid allows for it. */
data class WidgetInfo(
    val id: String,
    val name: String,
    val description: String,
    val rules: SizeRules,
    val options: List<WidgetOption> = emptyList(),
)

/** Values of [WidgetOption]s for one widget; null means "use the global display preference". */
@Serializable
data class WidgetOptions(val sparkline: Boolean? = null, val temperature: Boolean? = null)

/**
 * Every widget the dashboard can show. Removing a widget from the dashboard never removes it from here: the
 * library lists the ones not on the dashboard so they can be added back.
 *
 * Sizes are in cells (about 80–120 dp wide, 80 dp tall). The phone grid has 4 columns, so 2 columns is half the
 * width and 4 the full width.
 */
object WidgetCatalog {
    private fun rules(min: Span, default: Span, max: Span, vararg extra: Span) =
        SizeRules(min, default, max, (listOf(min, default) + extra + max).distinct().sortedWith(compareBy({ it.w * it.h }, { it.w })))

    private val metric = rules(Span(2, 2), Span(2, 2), Span(6, 4), Span(4, 2), Span(4, 3))
    private val metricOptions = listOf(WidgetOption.SPARKLINE, WidgetOption.TEMPERATURE)

    val all: List<WidgetInfo> = listOf(
        WidgetInfo("pc", "PC", "CPU, RAM e scheda video in una sola scheda, con le temperature di processore e GPU.",
            rules(Span(2, 3), Span(4, 3), Span(8, 4), Span(3, 3), Span(6, 3))),
        WidgetInfo("mail", "Posta", "Le email non lette, con quelle che sembrano aspettare una risposta (account Google collegato ad Aurora).",
            rules(Span(2, 3), Span(4, 3), Span(8, 6), Span(3, 4), Span(4, 4))),
        WidgetInfo("calendar", "Calendario", "I prossimi appuntamenti del calendario Google collegato ad Aurora.",
            rules(Span(2, 3), Span(4, 3), Span(8, 6), Span(3, 4), Span(4, 4))),
        WidgetInfo("brief", "Brief del giorno", "Meteo, impegni, posta e frigo in breve, con il briefing a voce di Aurora.",
            rules(Span(2, 3), Span(4, 3), Span(8, 4), Span(3, 4), Span(4, 4))),
        WidgetInfo("notes", "Note", "Il grafo delle note di Aurora: toccalo per aprirlo.",
            rules(Span(2, 3), Span(4, 3), Span(8, 6), Span(3, 4), Span(4, 4))),
        WidgetInfo("automations", "Automazioni", "Le tue frasi per Aurora e i promemoria in programma.",
            rules(Span(2, 3), Span(4, 3), Span(8, 4), Span(6, 3))),
        WidgetInfo("map", "Mappa olografica", "Il paese in cui ti trovi, con regione, coordinate e ora locale. Posizione dal telefono o scelta a mano.",
            rules(Span(4, 3), Span(6, 4), Span(12, 8), Span(4, 4), Span(6, 5), Span(8, 6))),
        WidgetInfo("clock", "Orologio", "Ora e data grandi, con il luogo in cui ti trovi.",
            rules(Span(2, 2), Span(3, 3), Span(6, 4), Span(4, 2), Span(4, 3))),
        WidgetInfo("cpu", "CPU", "Utilizzo del processore con anello, modello e temperatura.", metric, metricOptions),
        WidgetInfo("ram", "RAM", "Memoria usata e totale.", metric, listOf(WidgetOption.SPARKLINE)),
        WidgetInfo("gpu", "GPU", "Utilizzo della scheda video con modello e temperatura.", metric, metricOptions),
        WidgetInfo("disk", "Disco", "Spazio occupato su tutte le unità.", rules(Span(2, 2), Span(2, 2), Span(4, 3), Span(4, 2))),
        WidgetInfo("spotify", "Spotify", "Brano in riproduzione, copertina e controlli del player.",
            rules(Span(2, 3), Span(4, 4), Span(8, 6), Span(4, 3), Span(6, 5))),
        WidgetInfo("shortcuts", "Scorciatoie", "Accesso rapido ad applicazioni, audio, sistema e macro.",
            rules(Span(2, 2), Span(4, 2), Span(8, 3), Span(2, 3), Span(4, 3))),
        WidgetInfo("quick", "Controlli rapidi", "Blocca, sospendi, riavvia o spegni il PC.",
            rules(Span(2, 2), Span(4, 2), Span(8, 3), Span(2, 3))),
        WidgetInfo("sonar", "SteelSeries Sonar", "Mixer dei canali Sonar e preset del microfono.",
            rules(Span(2, 4), Span(4, 4), Span(8, 6), Span(6, 4))),
        WidgetInfo("smarthome", "Casa smart", "Luci e prese in rete locale (Magic Home, Tapo, Smart Life/Tuya): accensione, luminosità e colore.",
            rules(Span(2, 3), Span(4, 4), Span(12, 8), Span(4, 3), Span(6, 4), Span(4, 6))),
        WidgetInfo("jarvis", "Aurora", "L'assistente con Gemini: \"Aurora, svegliati\" e chiedi a voce o per iscritto di aprire app, cercare, gestire musica e casa smart.",
            rules(Span(4, 1), Span(4, 1), Span(8, 2), Span(6, 1), Span(4, 2))),
        WidgetInfo("remote", "Telecomando", "I tasti imparati dal Broadlink (IR/RF): TV, condizionatore, stereo…",
            rules(Span(2, 2), Span(4, 3), Span(8, 6), Span(4, 4))),
        WidgetInfo("network", "Rete", "Velocità di download e upload in tempo reale.",
            rules(Span(2, 2), Span(4, 3), Span(8, 4), Span(4, 2)), listOf(WidgetOption.SPARKLINE)),
        WidgetInfo("apps", "Applicazioni attive", "Le applicazioni che usano più memoria.",
            rules(Span(2, 3), Span(4, 4), Span(8, 8), Span(4, 3), Span(4, 6))),
        WidgetInfo("equalizer", "Equalizzatore (APO)", "Bande e preset di Equalizer APO.",
            rules(Span(2, 3), Span(4, 3), Span(8, 4), Span(4, 4))),
        WidgetInfo("cpu_temp", "Temperatura CPU", "Temperatura del processore.", metric, listOf(WidgetOption.SPARKLINE)),
        WidgetInfo("gpu_temp", "Temperatura GPU", "Temperatura della scheda video.", metric, listOf(WidgetOption.SPARKLINE)),
        WidgetInfo("pc_temps", "Temperature PC", "Tutte le temperature del PC: processore, scheda video, dischi e scheda madre (con LibreHardwareMonitor).",
            rules(Span(2, 3), Span(4, 3), Span(8, 6), Span(4, 4), Span(4, 5))),
        WidgetInfo("fans", "Ventole", "Giri al minuto di ogni ventola del PC, più consumi e tensioni principali (con LibreHardwareMonitor).",
            rules(Span(2, 3), Span(4, 3), Span(8, 6), Span(4, 4))),
        WidgetInfo("storage", "Archiviazione", "Spazio libero per ogni unità.", rules(Span(2, 2), Span(4, 3), Span(8, 6), Span(4, 4))),
        WidgetInfo("system", "Info sistema", "Nome del PC, sistema operativo, tempo di accensione.",
            rules(Span(2, 3), Span(4, 3), Span(6, 4), Span(2, 3))),
        WidgetInfo("processes", "Processi più pesanti", "I processi che usano più CPU.",
            rules(Span(2, 3), Span(4, 4), Span(8, 6), Span(4, 3))),
    )

    private val byId = all.associateBy { it.id }

    operator fun get(id: String): WidgetInfo? = byId[id]

    fun rulesOf(id: String): SizeRules? = byId[id]?.rules

    /** Rules for ids that are known; unknown ids get a 2×2 fallback so stale layouts never crash. */
    fun rulesOrDefault(id: String): SizeRules = rulesOf(id) ?: FALLBACK

    private val FALLBACK = SizeRules(Span(2, 2), Span(2, 2), Span(4, 4))
}
