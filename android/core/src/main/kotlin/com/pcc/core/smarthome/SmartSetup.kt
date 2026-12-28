package com.pcc.core.smarthome

/**
 * Logic behind the guided "Aggiungi dispositivi" flow of Settings → Casa smart: which app to link, which devices
 * found on the LAN can be added in one tap, names that don't clash, and errors rewritten with their likely cause.
 * Kept out of [SmartHome] so the device model and the setup screen can change independently.
 */
object SmartSetup {
    /** The choices of the first step ("Cosa vuoi collegare?"). */
    enum class Source(val title: String, val hint: String) {
        SMART_LIFE("Smart Life / Tuya", "Scansioni un QR con l'app e trovo tutto"),
        TAPO("TP-Link Tapo", "Email e password dell'app Tapo, una volta"),
        BROADLINK("Broadlink", "Nessun account: lo cerco in rete"),
        MAGIC_HOME("Magic Home", "Strisce e lampadine LED: le cerco in rete"),
        /** Surplife is Zengge's newer app for the same Wi-Fi controllers as Magic Home: same LAN protocol. */
        SURPLIFE("Surplife", "Luci LED Wi-Fi (stessa famiglia di Magic Home): le cerco in rete"),
        ALL("Non lo so", "Cerco tutto in rete"),
    }

    /** What a found device needs before it can be added, or null when one tap is enough. */
    enum class Missing { SMART_LIFE, TAPO, BROADLINK_UNLOCK }

    /** A device found on the LAN as shown in the "Trovati in rete" step. */
    data class Candidate(
        val found: DiscoveredSmartDevice, val name: String, val missing: Missing? = null,
    ) {
        val alreadyAdded get() = found.addedAs != null
        val addable get() = !alreadyAdded && missing == null
        // Lights behind the MeRGBW bridge share its address: the MAC tells them apart.
        val key get() = "${found.provider}@${found.host}" + if (found.provider == "mergbw") "/${found.mac}" else ""
    }

    /** Only the providers that [source] is about; [Source.ALL] keeps everything. */
    fun filter(found: List<DiscoveredSmartDevice>, source: Source): List<DiscoveredSmartDevice> = when (source) {
        Source.BROADLINK -> found.filter { it.provider == "broadlink" }
        Source.MAGIC_HOME, Source.SURPLIFE -> found.filter { it.provider == "magichome" }
        Source.TAPO -> found.filter { it.provider == "tapo" }
        Source.SMART_LIFE -> found.filter { it.provider == "tuya" }
        Source.ALL -> found
    }

    /**
     * Found devices → rows with a unique, readable name (the device's own name, else "Luce Magic Home 2"…) and what
     * is missing to add them. Names already used by [existingNames] are skipped, so saving never fails on a clash.
     * New devices come first, then those that need something, then those already added.
     */
    fun candidates(found: List<DiscoveredSmartDevice>, existingNames: Collection<String>): List<Candidate> {
        val used = existingNames.map { it.lowercase() }.toMutableSet()
        fun unique(base: String): String {
            val clean = base.trim().take(50).ifBlank { "Dispositivo" }
            var name = clean; var n = 2
            while (name.lowercase() in used) name = "$clean ${n++}"
            used += name.lowercase()
            return name
        }
        return found.map { f ->
            val missing = when {
                f.addedAs != null -> null
                f.note == null -> null
                f.provider == "tuya" -> Missing.SMART_LIFE
                f.provider == "tapo" -> Missing.TAPO
                f.provider == "broadlink" -> Missing.BROADLINK_UNLOCK
                else -> null
            }
            val name = f.addedAs ?: unique(f.name?.takeIf { it.isNotBlank() } ?: defaultName(f))
            Candidate(f, name, missing)
        }.sortedBy { when { it.addable -> 0; it.missing != null -> 1; else -> 2 } }
    }

    /** "Telecomando Broadlink", "Luce Magic Home", "Presa Tapo"… */
    fun defaultName(f: DiscoveredSmartDevice): String {
        val brand = when (f.provider) { "tuya" -> "Smart Life"; "tapo" -> "Tapo"; else -> SmartHome.providerLabel(f.provider) }
        return "${SmartHome.kindLabel(if (f.provider == "broadlink") SmartHome.REMOTE else f.kind)} $brand"
    }

    /** The save request for a found device, with the name chosen in [candidates]. */
    fun input(c: Candidate): SmartDeviceInput {
        val f = c.found
        return SmartDeviceInput(
            name = c.name, provider = f.provider, kind = if (f.provider == "broadlink") SmartHome.REMOTE else f.kind, host = f.host,
            mac = f.mac, model = f.model, tuyaId = f.tuyaId, devType = f.devType,
            tuyaVersion = if (f.provider == "tuya") f.tuyaVersion?.takeIf { it in listOf("3.3", "3.4", "3.5") } ?: "3.3" else null,
        )
    }

    /** One sentence for a missing requirement, in Italian. */
    fun missingText(m: Missing): String = when (m) {
        Missing.SMART_LIFE -> "Collega Smart Life: da lì leggo la chiave e lo aggiungo da solo."
        Missing.TAPO -> "Collega l'account Tapo: serve per comandarlo."
        Missing.BROADLINK_UNLOCK -> "Nell'app Broadlink disattiva \"Blocca dispositivo\", poi cerca di nuovo."
    }

    /**
     * A device or sync error rewritten as cause + what to do. Unknown messages are kept as they are, since the
     * agent's own wording is better than a wrong guess.
     */
    fun explain(error: String?, provider: String? = null): String {
        val e = error?.trim().orEmpty()
        val l = e.lowercase()
        return when {
            "offline in smart life" in l || "è offline" in l ->
                "Smart Life lo vede offline: è spento dall'interruttore o ha perso il Wi-Fi di casa."
            "smart life non collegato" in l -> "Collega Smart Life su questo telefono (Casa smart → Smart Life): funziona anche fuori casa e col PC spento."
            e.isEmpty() || "non risponde" in l || "non raggiungibile" in l || "timed out" in l || "timeout" in l ||
                "unreachable" in l || "refused" in l || "no route" in l ->
                if ("cloud" in l) "Il servizio online non risponde ora. Riprova tra qualche minuto."
                else if (provider == "tuya") "Il PC non lo raggiunge in rete locale. Collega Smart Life (anche su questo telefono) per comandarlo via internet, da ovunque."
                else "Non risponde in rete locale. È acceso dall'interruttore? Se ha cambiato indirizzo tocca Aggiorna."
            "local key" in l || "chiave" in l || "decrypt" in l || "hmac" in l || "padding" in l ->
                "La chiave del dispositivo non vale più (succede se lo riassoci nell'app). Tocca Aggiorna per rileggerla da Smart Life."
            "password" in l || "credenzial" in l || "unauthorized" in l || "401" in l || "403" in l || "login" in l || "accesso negato" in l ->
                "L'account ha rifiutato l'accesso. Ricontrolla email e password in Aggiungi dispositivi."
            "bloccat" in l || "locked" in l -> missingText(Missing.BROADLINK_UNLOCK)
            "nessun pc" in l -> "Nessun PC collegato: abbina prima il PC in Impostazioni."
            else -> e
        }
    }

    /** Devices by room (rooms in alphabetical order, devices without a room last under [NO_ROOM]). */
    fun byRoom(devices: List<SmartDevice>): List<Pair<String, List<SmartDevice>>> =
        SmartHome.sorted(devices).groupBy { it.room?.trim()?.takeIf { r -> r.isNotEmpty() } ?: NO_ROOM }
            .toList().sortedWith(compareBy({ it.first == NO_ROOM }, { it.first.lowercase() }))

    const val NO_ROOM = "Senza stanza"

    /** Short state for a device row: label + whether it is a problem. */
    fun stateLabel(d: SmartDevice): Pair<String, Boolean>? {
        val s = d.state ?: return null
        return when {
            d.provider == "tuya" && !d.hasLocalKey && !s.online -> "Manca la chiave" to true
            !s.online -> "Non risponde" to true
            d.kind == SmartHome.REMOTE -> "Pronto" to false
            s.on == true -> "Accesa" to false
            s.on == false -> "Spenta" to false
            else -> "Pronto" to false
        }
    }

    /** Title of the result after linking an account and syncing. */
    fun resultTitle(r: SmartSyncResult): String = when (val n = r.added.size) {
        0 -> if (r.updated.isEmpty()) "Nessun dispositivo nuovo" else "Tutto aggiornato"
        1 -> "Ho aggiunto 1 dispositivo"
        else -> "Ho aggiunto $n dispositivi"
    }
}
