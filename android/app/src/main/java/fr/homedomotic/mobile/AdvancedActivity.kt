package fr.homedomotic.mobile

import android.app.Activity
import android.app.AlertDialog
import android.content.Intent
import android.graphics.Color
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.os.Bundle
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import android.net.NetworkRequest
import android.net.Uri
import android.text.InputType
import android.view.View
import android.widget.ArrayAdapter
import android.widget.Button
import android.widget.CheckBox
import android.widget.EditText
import android.widget.HorizontalScrollView
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.SeekBar
import android.widget.Spinner
import android.widget.TextView
import android.widget.AdapterView
import org.json.JSONArray
import org.json.JSONObject
import org.json.JSONTokener
import java.util.concurrent.Executors
import java.util.UUID

class AdvancedActivity : Activity() {
    private val homeBackground = Color.rgb(27, 14, 21)
    private val surface = Color.rgb(49, 27, 38)
    private val accent = Color.rgb(201, 52, 78)
    private val foregroundColor = Color.rgb(255, 244, 246)
    private val secondary = Color.rgb(221, 181, 190)
    private val api by lazy { SupabaseApi.shared(this) }
    private val local by lazy { LocalApi(this) }
    private var active: MobileApi = api
    private val cache by lazy { ConfigCache(this) }
    private val worker = Executors.newSingleThreadExecutor()
    private lateinit var root: LinearLayout
    private lateinit var status: TextView
    private lateinit var loginPanel: LinearLayout
    private lateinit var homePanel: LinearLayout
    private lateinit var devicesPanel: LinearLayout
    private lateinit var commandsPanel: LinearLayout
    private lateinit var configPanel: LinearLayout
    private lateinit var learningPanel: LinearLayout
    private lateinit var factsPanel: LinearLayout
    private lateinit var presetFields: LinearLayout
    private lateinit var presetSpinner: Spinner
    private lateinit var configKind: Spinner
    private lateinit var configEditor: EditText
    private lateinit var advancedControls: LinearLayout
    private lateinit var guideName: EditText
    private lateinit var guideEnabled: CheckBox
    private lateinit var guideTrigger: Spinner
    private lateinit var guideTriggerDevice: Spinner
    private lateinit var guideTriggerProperty: EditText
    private lateinit var guideTriggerValue: EditText
    private lateinit var guideTime: EditText
    private lateinit var guideProfile: Spinner
    private lateinit var guideOffset: EditText
    private lateinit var guideCondition: CheckBox
    private lateinit var guideConditionDevice: Spinner
    private lateinit var guideConditionProperty: EditText
    private lateinit var guideConditionOperator: Spinner
    private lateinit var guideConditionValue: EditText
    private lateinit var guideAction: Spinner
    private lateinit var guideActionDevice: Spinner
    private lateinit var guideActionProperty: EditText
    private lateinit var guideActionValue: EditText
    private lateinit var guideActionRoom: Spinner
    private lateinit var guideActionState: Spinner
    private lateinit var triggerDeviceFields: LinearLayout
    private lateinit var triggerClockFields: LinearLayout
    private lateinit var triggerSunFields: LinearLayout
    private lateinit var conditionFields: LinearLayout
    private lateinit var actionDeviceFields: LinearLayout
    private lateinit var actionRoomFields: LinearLayout
    private lateinit var guideFeedback: TextView
    private lateinit var guideSaveButton: Button
    private lateinit var guideSimulateButton: Button
    private var cachedRooms: List<ConfigDocument> = emptyList()
    private var cachedNetworkDevices: List<ConfigDocument> = emptyList()
    private var cachedPresets: List<PresetDocument> = emptyList()
    private lateinit var roomSpinner: Spinner
    private lateinit var roomName: EditText
    private lateinit var planView: PlanView
    private var selectedConfigId: String? = null
    private var pendingSuggestion: JSONObject? = null
    private var online = false
    private lateinit var historyPanel: LinearLayout
    private lateinit var spinner: Spinner
    private lateinit var lightSpinner: Spinner
    private lateinit var property: EditText
    private lateinit var value: EditText
    private var home: Home? = null
    private var devices: List<Device> = emptyList()
    private var lights: List<Device> = emptyList()
    private var connectivityCallback: ConnectivityManager.NetworkCallback? = null

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        window.statusBarColor = homeBackground
        window.navigationBarColor = homeBackground
        root = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(dp(16), dp(22), dp(16), dp(32));setBackgroundColor(homeBackground) }
        setContentView(ScrollView(this).apply { addView(root);setBackgroundColor(homeBackground);isFillViewport=true })
        text(root, "⌂  HomeDomotic", 26f)
        status = text(root, "Connexion au Pi", 16f)

        loginPanel = panel(root).apply {background=null;setPadding(0,0,0,0)}
        val localPanel=panel(loginPanel)
        text(localPanel,"Sur le Wi-Fi du foyer",20f)
        text(localPanel, "Sur le même Wi-Fi, ouvrez l'interface du Pi dans un navigateur. Dans Réglages > Association Android locale, touchez « Créer un code ». Saisissez ici le code et l'empreinte SHA-256 affichés sur le Pi.", 14f)
        val localCode = input(localPanel, "Code temporaire à 8 chiffres")
        val localFingerprint = input(localPanel, "Empreinte SHA-256 affichée sur le Pi")
        button(localPanel, "Associer au Pi") {
            runTask("Recherche du Pi…") {
                val pairedHome = local.pair(localCode.text.toString().trim(), localFingerprint.text.toString().trim())
                home = pairedHome; cache.saveHome(pairedHome); active = local; online = true
                runOnUiThread { loginPanel.visibility = View.GONE; homePanel.visibility = View.VISIBLE }
                refresh()
            }
        }
        val remotePanel=panel(loginPanel).apply { if (!SupabaseApi.configured) visibility = View.GONE }
        text(remotePanel,"À distance avec Supabase",20f)
        val email = input(remotePanel, "Adresse e-mail")
        val password = input(remotePanel, "Mot de passe").apply {
            inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_PASSWORD
        }
        button(remotePanel, "Se connecter à distance") {
            runTask("Connexion…") {
                api.signIn(email.text.toString(), password.text.toString())
                home = api.firstHome()
                cache.saveHome(requireNotNull(home))
                online=true
                runOnUiThread { loginPanel.visibility = View.GONE; homePanel.visibility = View.VISIBLE }
                refresh()
            }
        }
        button(remotePanel, "Définir ou réinitialiser le mot de passe") {
            runTask("Envoi du lien…") {
                api.requestPasswordReset(email.text.toString())
                runOnUiThread { status.text = "Consultez votre e-mail et ouvrez le lien sur ce téléphone." }
            }
        }

        homePanel = panel(root).apply { visibility = View.GONE; background=null;setPadding(0,0,0,0) }
        text(homePanel, "Appareils", 22f)
        devicesPanel = panel(homePanel)
        button(homePanel, "Actualiser") { runTask("Actualisation…") { refresh() } }
        text(homePanel, "Envoyer une action", 22f)
        spinner = Spinner(this).also { homePanel.addView(it) }
        button(homePanel, "Historique du capteur sélectionné") {
            val selected = spinner.selectedItemPosition
            runTask("Chargement de l'historique…") {
                selectBackend()
                val device = devices.getOrNull(selected) ?: error("Aucun appareil disponible.")
                val history = active.history(requireNotNull(home).id, device.id)
                runOnUiThread {
                    historyPanel.removeAllViews()
                    if (history.isEmpty()) text(historyPanel, "Aucun historique disponible.", 14f)
                    else history.forEach { text(historyPanel, it, 14f) }
                }
            }
        }
        historyPanel = panel(homePanel)
        text(homePanel, "Éclairage", 20f)
        lightSpinner=Spinner(this).also {homePanel.addView(it)}
        button(homePanel, "Allumer") { sendLight("state", "ON") }
        button(homePanel, "Éteindre") { sendLight("state", "OFF") }
        val brightnessLabel = text(homePanel, "Luminosité : 200 / 254", 16f)
        val brightnessBar = SeekBar(this).apply { max = 254; progress = 200; homePanel.addView(this) }
        brightnessBar.setOnSeekBarChangeListener(onProgress { brightnessLabel.text = "Luminosité : $it / 254" })
        button(homePanel, "Appliquer la luminosité") { sendLight("brightness", brightnessBar.progress) }
        val temperatureLabel = text(homePanel, "Blanc froid → chaud : 300", 16f)
        val temperatureBar = SeekBar(this).apply { max = 370 - 153; progress = 300 - 153; homePanel.addView(this) }
        temperatureBar.setOnSeekBarChangeListener(onProgress { temperatureLabel.text = "Blanc froid → chaud : ${it + 153}" })
        button(homePanel, "Appliquer le blanc") { sendLight("color_temp", temperatureBar.progress + 153) }
        val hexColor = input(homePanel, "Couleur hexadécimale #RRGGBB").apply { setText("#ff0000") }
        button(homePanel, "Appliquer la couleur") {
            val hex = hexColor.text.toString().trim()
            if (!Regex("#[0-9A-Fa-f]{6}").matches(hex)) status.text = "Couleur invalide : utiliser #RRGGBB"
            else sendLight("color", JSONObject().put("hex", hex))
        }
        text(homePanel, "Commande avancée", 20f)
        property = input(homePanel, "Propriété (ex. state)").apply { setText("state") }
        value = input(homePanel, "Valeur JSON (ex. \"ON\")").apply { setText("\"ON\"") }
        button(homePanel, "Envoyer") {
            val selected = spinner.selectedItemPosition
            val prop = property.text.toString().trim()
            val raw = value.text.toString()
            runTask("Envoi…") {
                selectBackend()
                val device = devices.getOrNull(selected) ?: error("Aucun appareil disponible.")
                require(Regex("[A-Za-z][A-Za-z0-9_]*").matches(prop)) { "Propriété invalide." }
                val parsed = JSONTokener(raw).nextValue()
                require(parsed !is JSONArray && (parsed !is JSONObject ||
                    (prop == "color" && parsed.length() == 1 && Regex("#[0-9A-Fa-f]{6}").matches(parsed.optString("hex"))))) {
                    "Valeur invalide. Pour color : {\"hex\":\"#RRGGBB\"}."
                }
                active.send(requireNotNull(home).id, device.id, prop, parsed)
                refresh()
            }
        }
        text(homePanel, "Dernières commandes", 22f)
        commandsPanel = panel(homePanel)
        text(homePanel,"Plan de l’appartement",22f)
        roomSpinner=Spinner(this).also {homePanel.addView(it)}
        roomName=input(homePanel,"Nom de la pièce")
        planView=PlanView(this).also {
            homePanel.addView(it,LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT,resources.displayMetrics.density.times(300).toInt()))
        }
        roomSpinner.onItemSelectedListener=object:AdapterView.OnItemSelectedListener {
            override fun onItemSelected(parent: android.widget.AdapterView<*>?,view: View?,position: Int,id: Long) {
                val room=cachedRooms.getOrNull(position)
                planView.selectedRoom=room;roomName.setText(room?.data?.optString("name")?:"")
            }
            override fun onNothingSelected(parent: android.widget.AdapterView<*>?) {}
        }
        button(homePanel,"Tracer une nouvelle pièce"){planView.clearDraft();roomName.setText("")}
        button(homePanel,"Enregistrer la pièce"){
            try {
                require(planView.polygon().length()>=3){"Placez au moins trois points sur le plan."}
                val data=JSONObject().put("name",roomName.text.toString()).put("polygon",planView.polygon())
                val homeId=requireNotNull(home).id
                val id=planView.selectedRoom?.id
                worker.execute {
                    try {cache.saveLocal(homeId,"room",data,id);runOnUiThread {renderOffline();queueSync();status.text="Pièce enregistrée localement."}}
                    catch(error:Exception){runOnUiThread {status.text=error.message}}
                }
            }catch(error: Exception){status.text=error.message}
        }
        text(homePanel,"Assistants de scénarios",22f)
        text(homePanel,"Habitudes détectées",22f)
        learningPanel=panel(homePanel)
        presetSpinner=Spinner(this).also {homePanel.addView(it)}
        presetFields=panel(homePanel)
        presetSpinner.onItemSelectedListener=object:AdapterView.OnItemSelectedListener {
            override fun onItemSelected(parent: android.widget.AdapterView<*>?,view: View?,position: Int,id: Long)=renderPresetFields()
            override fun onNothingSelected(parent: android.widget.AdapterView<*>?) {}
        }
        button(homePanel,"Préparer le scénario") { preparePreset() }
        text(homePanel,"Créer un scénario guidé",22f)
        val guidePanel=panel(homePanel)
        guideName=input(guidePanel,"Nom du scénario")
        guideEnabled=CheckBox(this).apply {text="Activer après enregistrement";setTextColor(foregroundColor);guidePanel.addView(this)}
        text(guidePanel,"Quand…",20f)
        guideTrigger=choice(guidePanel,listOf("Un appareil change","À une heure donnée","Lever du soleil","Coucher du soleil"))
        triggerDeviceFields=panel(guidePanel)
        text(triggerDeviceFields,"Appareil déclencheur",14f)
        guideTriggerDevice=choice(triggerDeviceFields,emptyList())
        guideTriggerProperty=input(triggerDeviceFields,"Propriété observée, ex. occupancy").apply {setText("occupancy")}
        guideTriggerValue=input(triggerDeviceFields,"Valeur JSON attendue, ex. true").apply {setText("true")}
        triggerClockFields=panel(guidePanel)
        guideTime=input(triggerClockFields,"Heure HH:mm").apply {setText("18:00")}
        text(triggerClockFields,"Jours concernés",14f)
        guideProfile=choice(triggerClockFields,listOf("Tous les jours","Semaine","Week-end"))
        triggerSunFields=panel(guidePanel)
        guideOffset=input(triggerSunFields,"Décalage en minutes (-180 à 180)").apply {setText("0");inputType=InputType.TYPE_CLASS_NUMBER or InputType.TYPE_NUMBER_FLAG_SIGNED}
        guideCondition=CheckBox(this).apply {text="Ajouter une condition sur une mesure";setTextColor(foregroundColor);guidePanel.addView(this)}
        conditionFields=panel(guidePanel)
        text(conditionFields,"Capteur à comparer",14f)
        guideConditionDevice=choice(conditionFields,emptyList())
        guideConditionProperty=input(conditionFields,"Mesure, ex. illuminance").apply {setText("illuminance")}
        guideConditionOperator=choice(conditionFields,listOf("Inférieure à","Inférieure ou égale","Supérieure à","Supérieure ou égale","Égale à"))
        guideConditionValue=input(conditionFields,"Valeur JSON, ex. 30").apply {setText("30")}
        text(guidePanel,"Alors…",20f)
        guideAction=choice(guidePanel,listOf("Commander un appareil","Éclairage d’une pièce","Éteindre toutes les lumières"))
        actionDeviceFields=panel(guidePanel)
        text(actionDeviceFields,"Appareil à commander",14f)
        guideActionDevice=choice(actionDeviceFields,emptyList())
        guideActionProperty=input(actionDeviceFields,"Propriété à commander").apply {setText("state")}
        guideActionValue=input(actionDeviceFields,"Valeur JSON, ex. \"ON\"").apply {setText("\"ON\"")}
        actionRoomFields=panel(guidePanel)
        text(actionRoomFields,"Pièce à éclairer",14f)
        guideActionRoom=choice(actionRoomFields,emptyList())
        text(actionRoomFields,"État souhaité",14f)
        guideActionState=choice(actionRoomFields,listOf("Allumer","Éteindre"))
        guideFeedback=text(guidePanel,"",14f)
        guideTrigger.onItemSelectedListener=selectionListener { updateGuideVisibility() }
        guideAction.onItemSelectedListener=selectionListener { updateGuideVisibility() }
        guideCondition.setOnCheckedChangeListener { _,_ -> updateGuideVisibility() }
        updateGuideVisibility()
        guideSaveButton=button(guidePanel,"Enregistrer le scénario") { saveGuidedScenario() }
        guideSimulateButton=button(guidePanel,"Simuler sans action") {
            try { configEditor.setText(guidedScenario().toString(2));simulateScenario() }
            catch(error: Exception){guideFeedback.text=error.message}
        }
        text(homePanel,"Configuration et scénarios",22f)
        configPanel=panel(homePanel)
        configKind=Spinner(this).also {homePanel.addView(it)}
        configKind.adapter=ArrayAdapter(this,android.R.layout.simple_spinner_dropdown_item,
            listOf("automation","room","assignment","network_device","settings","mode","schedule_exception"))
        advancedControls=panel(homePanel).apply {visibility=View.GONE}
        configEditor=input(advancedControls,"Configuration JSON").apply {
            minLines=8;inputType=InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_MULTI_LINE
        }
        button(homePanel,"Afficher ou masquer le JSON avancé") { advancedControls.visibility=if(advancedControls.visibility==View.VISIBLE)View.GONE else View.VISIBLE }
        configKind.onItemSelectedListener=object:AdapterView.OnItemSelectedListener {
            override fun onItemSelected(parent: android.widget.AdapterView<*>?,view: View?,position: Int,id: Long) {
                if(selectedConfigId==null&&configEditor.text.isBlank())
                    configEditor.setText(configTemplate(configKind.selectedItem.toString()).toString(2))
                if(configKind.selectedItem.toString()!="automation"){
                    advancedControls.visibility=View.VISIBLE
                    guideSaveButton.isEnabled=false;guideSimulateButton.isEnabled=false
                    guideFeedback.text="Le formulaire guidé sert aux scénarios. Utilisez le JSON pour ce réglage."
                }
            }
            override fun onNothingSelected(parent: android.widget.AdapterView<*>?) {}
        }
        button(advancedControls,"Nouveau réglage"){
            pendingSuggestion=null
            selectedConfigId=null
            configEditor.setText(configTemplate(configKind.selectedItem.toString()).toString(2))
        }
        button(advancedControls,"Nouveau scénario"){pendingSuggestion=null;selectedConfigId=null;configKind.setSelection(0);loadGuidedScenario(emptyScenario())}
        button(advancedControls,"Enregistrer hors ligne"){
            try {
                val kind=configKind.selectedItem.toString()
                if(pendingSuggestion!=null)require(kind=="automation"){"La suggestion doit être enregistrée comme scénario."}
                val data=JSONObject(configEditor.text.toString())
                val homeId=requireNotNull(home).id
                val id=selectedConfigId
                val suggestion=pendingSuggestion
                worker.execute {
                    try {
                        val item=cache.saveLocal(homeId,kind,data,id)
                        suggestion?.let { cache.saveLocal(homeId,"learning_decision",
                            JSONObject().put("key",it.getString("id")).put("status","accepted")
                                .put("automationId",item.id),it.getString("decisionId")) }
                        runOnUiThread {
                            selectedConfigId=item.id;pendingSuggestion=null;renderOffline();queueSync()
                            status.text="Enregistré localement ; synchronisation dès que possible."
                        }
                    }catch(error:Exception){runOnUiThread {status.text=error.message}}
                }
            }catch(error: Exception){status.text=error.message}
        }
        button(advancedControls,"Simuler sans action"){simulateScenario()}
        factsPanel=panel(homePanel)
        text(homePanel,"Prévisions Open-Meteo · données CC BY 4.0",12f)
        organizeHome()
        cache.home()?.let {
            home=it;homePanel.visibility=View.VISIBLE
            devices=cache.devices(it.id)
            for(target in listOf(guideTriggerDevice,guideConditionDevice,guideActionDevice))
                updateChoice(target,devices.map {device->device.name})
            renderOffline()
            status.text="Mode hors ligne · connexion nécessaire pour synchroniser"
            worker.execute { runCatching { if (local.reachable() || api.canRestoreSession()) refresh() } }
        }
        val connectivity = getSystemService(CONNECTIVITY_SERVICE) as ConnectivityManager
        connectivityCallback = object : ConnectivityManager.NetworkCallback() {
            override fun onAvailable(network: Network) { scheduleNetworkRefresh() }
            override fun onLost(network: Network) { scheduleNetworkRefresh() }
        }.also { connectivity.registerNetworkCallback(NetworkRequest.Builder()
            .addTransportType(NetworkCapabilities.TRANSPORT_WIFI).build(), it) }
        handleAuthLink(intent?.data)
    }

    private fun scheduleNetworkRefresh() {
        worker.execute { if (home != null) runCatching { refresh() }.onFailure {
            runOnUiThread { status.text = "Mode hors ligne · connexion nécessaire pour synchroniser"; renderOffline() }
        } }
    }

    private fun selectBackend() {
        if (local.reachable()) { active = local; home = local.home(); cache.saveHome(requireNotNull(home)) }
        else if (api.hasSession() || api.canRestoreSession() && api.restoreSession()) {
            if (active !== api || home == null) { home = api.firstHome(); cache.saveHome(requireNotNull(home)) }
            active = api
        }
        else { online = false; runOnUiThread { loginPanel.visibility = View.VISIBLE }; error("Pi introuvable.") }
        online = true
    }

    private fun refresh() {
        selectBackend()
        val current = requireNotNull(home)
        cache.sync(active,current.id)
        val newDevices = active.devices(current.id)
        cache.saveDevices(current.id,newDevices)
        val commands = active.recentCommands(current.id)
        val facts=active.facts(current.id)
        cache.saveSuggestions(current.id,(facts["learning:suggestions"] as? JSONObject)?.optJSONArray("suggestions")?:JSONArray())
        runOnUiThread {
            devices = newDevices
            for(target in listOf(guideTriggerDevice,guideConditionDevice,guideActionDevice))
                updateChoice(target,newDevices.map {it.name})
            loginPanel.visibility = View.GONE
            homePanel.visibility = View.VISIBLE
            status.text = "${current.name} · ${newDevices.size} appareil(s) · ${if(active===local)"Pi local" else "Supabase"}"
            devicesPanel.removeAllViews()
            if(newDevices.isEmpty())text(devicesPanel,"Aucun appareil associé pour le moment.",14f)
            newDevices.forEach {
                val note = when {
                    it.powerProbablyCut -> " · hors ligne · alimentation probablement coupée"
                    it.availability == "offline" -> " · hors ligne"
                    !it.stateFresh -> " · état en attente d’un nouveau rapport"
                    else -> ""
                }
                val card=panel(devicesPanel)
                text(card,it.name,20f)
                if(note.isNotEmpty())text(card,note.trim(' ','·'),14f)
                text(card,deviceSummary(it.state),15f)
            }
            spinner.adapter = ArrayAdapter(this, android.R.layout.simple_spinner_dropdown_item, newDevices.map { it.name })
            lights=newDevices.filter { runCatching {JSONObject(it.state).has("brightness")||JSONObject(it.state).has("color_temp")}.getOrDefault(false) }
            lightSpinner.adapter=ArrayAdapter(this,android.R.layout.simple_spinner_dropdown_item,lights.map {it.name})
            commandsPanel.removeAllViews()
            commands.forEach { text(commandsPanel, it, 14f) }
            factsPanel.removeAllViews()
            facts.filterKeys { it!="learning:suggestions" }.forEach { (key,value) -> text(factsPanel,"$key : $value",13f) }
            renderOffline()
        }
    }

    private fun renderOffline() {
        val current=home?:return
        worker.execute {
            val items=cache.list(current.id)
            val presets=cache.presets()
            val suggestions=cache.suggestions(current.id)
            runOnUiThread { if(home?.id==current.id)applyOffline(current.id,items,presets,suggestions) }
        }
    }

    private fun applyOffline(homeId:String,items:List<ConfigDocument>,presets:List<PresetDocument>,suggestions:JSONArray) {
        cachedRooms=items.filter {it.kind=="room"}
        cachedNetworkDevices=items.filter {it.kind=="network_device"}
        cachedPresets=presets
        configPanel.removeAllViews()
        items.filter { it.kind!="learning_decision" }.forEach { item ->
            val row=panel(configPanel)
            text(row,"${item.kind} · ${item.data.optString("name",item.data.optString("value",item.id))}",15f)
            button(row,"Modifier"){
                pendingSuggestion=null
                selectedConfigId=item.id
                val index=(0 until configKind.count).firstOrNull { configKind.getItemAtPosition(it)==item.kind }?:0
                configKind.setSelection(index)
                if(item.kind=="automation")loadGuidedScenario(item.data)
                else {configEditor.setText(item.data.toString(2));advancedControls.visibility=View.VISIBLE}
            }
            button(row,"Supprimer"){
                worker.execute {cache.deleteLocal(homeId,item);runOnUiThread {renderOffline();queueSync()} }
            }
        }
        roomSpinner.adapter=ArrayAdapter(this,android.R.layout.simple_spinner_dropdown_item,cachedRooms.map {it.data.optString("name")})
        updateChoice(guideActionRoom,cachedRooms.map {it.data.optString("name")})
        planView.rooms=cachedRooms
        renderLearning(homeId,suggestions,items.filter {it.kind=="learning_decision"}.map {it.data.optString("key")}.toSet())
        val previous=presetSpinner.selectedItemPosition
        presetSpinner.adapter=ArrayAdapter(this,android.R.layout.simple_spinner_dropdown_item,presets.map {it.title})
        if(previous in presets.indices)presetSpinner.setSelection(previous)
        renderPresetFields()
    }

    private fun renderLearning(homeId: String, rows:JSONArray, decided:Set<String>) {
        learningPanel.removeAllViews()
        val pending=(0 until rows.length()).map { rows.getJSONObject(it) }.filter { it.optString("id") !in decided }
        if(pending.isEmpty()) { text(learningPanel,"Aucune suggestion pour le moment.",14f);return }
        pending.forEach { suggestion ->
            val row=panel(learningPanel)
            text(row,"${suggestion.optString("title")} · ${suggestion.optInt("distinctDays")} jours · ${suggestion.optInt("occurrences")} observations · vers ${suggestion.optString("suggestedTime")}",16f)
            text(row,suggestion.optString("warning"),13f)
            button(row,"Examiner") { AlertDialog.Builder(this).setTitle(suggestion.optString("title"))
                .setMessage(suggestion.getJSONObject("scenario").toString(2)).setPositiveButton("Fermer",null).show() }
            button(row,"Modifier puis enregistrer") {
                pendingSuggestion=suggestion;selectedConfigId=suggestion.getString("automationId")
                configKind.setSelection(0);loadGuidedScenario(suggestion.getJSONObject("scenario"))
                status.text="Scénario actif préparé : vérifiez puis enregistrez."
            }
            button(row,"Créer actif") { AlertDialog.Builder(this).setTitle("Créer ce scénario actif ?")
                .setMessage(suggestion.optString("warning"))
                .setPositiveButton("Créer") { _,_ ->
                    worker.execute {
                        cache.saveLocal(homeId,"automation",suggestion.getJSONObject("scenario"),suggestion.getString("automationId"))
                        runOnUiThread {decideLearning(homeId,suggestion,"accepted");status.text="Scénario actif enregistré ; synchronisation dès que possible."}
                    }
                }.setNegativeButton("Annuler",null).show() }
            button(row,"Rejeter") { decideLearning(homeId,suggestion,"rejected") }
        }
    }

    private fun decideLearning(homeId: String, suggestion: JSONObject, decision: String) {
        val data=JSONObject().put("key",suggestion.getString("id")).put("status",decision)
        if(decision=="accepted")data.put("automationId",suggestion.getString("automationId"))
        worker.execute {
            cache.saveLocal(homeId,"learning_decision",data,suggestion.getString("decisionId"))
            runOnUiThread {renderOffline();queueSync()}
        }
    }

    private fun renderPresetFields() {
        if(!::presetFields.isInitialized)return
        presetFields.removeAllViews()
        val preset=cachedPresets.getOrNull(presetSpinner.selectedItemPosition)?:return
        text(presetFields,preset.description,14f)
        for(i in 0 until preset.parameters.length()){
            val field=preset.parameters.getJSONObject(i)
            text(presetFields,field.getString("label"),14f)
            val type=field.getString("type")
            val choices:List<Pair<String,String>>?=when(type){
                "device"->devices.map {it.id to it.name}
                "room"->cachedRooms.map {it.id to it.data.optString("name")}
                "network"->cachedNetworkDevices.map {it.id to it.data.optString("name")}
                "profile"->listOf("weekday" to "Semaine","weekend" to "Week-end","all" to "Tous")
                else->null
            }
            if(choices!=null){
                val spinner=Spinner(this).apply {tag=field.getString("name");presetFields.addView(this)}
                spinner.adapter=ArrayAdapter(this,android.R.layout.simple_spinner_dropdown_item,choices.map {it.second})
                spinner.setTag(R.id.preset_choice_ids,choices.map {it.first})
            }else input(presetFields,field.getString("label")).apply {
                tag=field.getString("name");setText(field.opt("default")?.toString()?:"")
                if(type=="number")inputType=InputType.TYPE_CLASS_NUMBER or InputType.TYPE_NUMBER_FLAG_DECIMAL
            }
        }
    }

    private fun preparePreset() {
        try {
            val preset=cachedPresets.getOrNull(presetSpinner.selectedItemPosition)?:error("Aucun assistant disponible hors ligne.")
            val values=mutableMapOf<String,Any>()
            for(i in 0 until preset.parameters.length()){
                val field=preset.parameters.getJSONObject(i)
                val name=field.getString("name")
                val view=(0 until presetFields.childCount).map {presetFields.getChildAt(it)}.firstOrNull {it.tag==name}
                    ?:error("Paramètre manquant : $name")
                values[name]=when(view) {
                    is Spinner -> {
                        @Suppress("UNCHECKED_CAST")
                        val ids=view.getTag(R.id.preset_choice_ids) as List<String>
                        ids.getOrNull(view.selectedItemPosition)?:error("Sélectionnez $name")
                    }
                    is EditText -> if(field.getString("type")=="number")view.text.toString().toDouble()else view.text.toString()
                    else -> error("Paramètre invalide")
                }
            }
            val scenario=instantiate(preset.template,values) as JSONObject
            pendingSuggestion=null;selectedConfigId=null;configKind.setSelection(0);loadGuidedScenario(scenario)
            status.text="Scénario préparé : vérifiez puis enregistrez."
        }catch(error: Exception){status.text=error.message}
    }

    private fun instantiate(value: Any?,values: Map<String,Any>):Any?=when(value){
        is JSONObject -> JSONObject().also {target->
            value.keys().forEach { key->target.put(key,instantiate(value.get(key),values)) }
        }
        is JSONArray -> JSONArray().also {target->
            for(i in 0 until value.length())target.put(instantiate(value.get(i),values))
        }
        is String -> if(value.startsWith("{{")&&value.endsWith("}}"))values[value.substring(2,value.length-2)]?:value else value
        else -> value
    }

    private fun emptyScenario()=JSONObject().put("schemaVersion",1).put("name","Nouveau scénario").put("enabled",false)
        .put("trigger",JSONObject().put("kind","device.changed").put("deviceId",devices.firstOrNull()?.id?:"")
            .put("property","occupancy").put("operator","eq").put("value",true))
        .put("conditions",JSONObject().put("all",JSONArray()))
        .put("actions",JSONArray().put(JSONObject().put("kind","device.set")
            .put("deviceId",devices.firstOrNull()?.id?:"").put("property","state").put("value","ON")))

    private fun configTemplate(kind: String):JSONObject=when(kind){
        "automation"->emptyScenario()
        "room"->JSONObject().put("name","Nouvelle pièce").put("polygon",JSONArray()
            .put(JSONArray().put(10).put(10)).put(JSONArray().put(40).put(10))
            .put(JSONArray().put(40).put(35)).put(JSONArray().put(10).put(35)))
        "assignment"->JSONObject().put("deviceId",devices.firstOrNull()?.id?:"")
            .put("roomId",cachedRooms.firstOrNull()?.id?:"")
            .put("role","light")
        "network_device"->JSONObject().put("name","Mon téléphone")
            .put("ip","192.168.1.42").put("mac","aa:bb:cc:dd:ee:ff").put("absenceMinutes",15)
        "settings"->JSONObject().put("latitude",0).put("longitude",0).put("timeZone","Europe/Berlin")
        "mode"->JSONObject().put("value","away").put("source","manual")
        "schedule_exception"->JSONObject().put("date",java.time.LocalDate.now().toString()).put("profile","weekend")
        else->JSONObject()
    }

    private fun queueSync() {
        if(!online)return
        worker.execute {
            try {selectBackend();cache.sync(active,requireNotNull(home).id);runOnUiThread {renderOffline();status.text="Configuration synchronisée."}}
            catch(error: Exception){runOnUiThread {status.text="Enregistré hors ligne · ${error.message}"}}
        }
    }

    private fun simulateScenario() {
        if(!online){status.text="Simulation disponible lorsque le Pi est joignable.";return}
        runTask("Simulation en attente du Pi…"){
            selectBackend()
            val scenario=JSONObject(configEditor.text.toString())
            val trigger=scenario.getJSONObject("trigger")
            val kind=trigger.getString("kind")
            val payload=JSONObject()
            when(kind){
                "device.changed" -> {
                    val property=trigger.getString("property");val expected=trigger.get("value")
                    val before=when(expected){true->false;false->true;is Number->expected.toDouble()-1;else->"__avant__"}
                    payload.put("deviceId",trigger.getString("deviceId"))
                        .put("previous",JSONObject().put(property,before))
                        .put("current",JSONObject().put(property,expected))
                }
                "network.enter","network.leave" -> payload.put("networkDeviceId",trigger.getString("networkDeviceId"))
                "clock.at" -> payload.put("time",trigger.getString("time")).put("profile",trigger.getString("profile"))
                "sunrise","sunset" -> payload.put("offsetMinutes",trigger.optInt("offsetMinutes",0))
            }
            val event=JSONObject().put("kind",kind).put("payload",payload).put("key",UUID.randomUUID().toString())
                .put("at",java.time.Instant.now().toString())
            val id=active.requestSimulation(requireNotNull(home).id,scenario,event)
            var answer:JSONObject?=null
            for(i in 0 until 10){
                Thread.sleep(1000)
                val current=active.simulationResult(id)
                if(current!=null&&current.optString("status")!="pending"){answer=current;break}
            }
            runOnUiThread {status.text=answer?.toString(2)?:"Simulation en attente : le Pi est peut-être hors ligne."}
        }
    }

    private fun runTask(label: String, action: () -> Unit) {
        status.text = label
        worker.execute {
            try { action() }
            catch (error: Exception) { runOnUiThread { status.text = error.message ?: "Erreur inconnue" } }
        }
    }

    private fun sendLight(property: String, value: Any) {
        val selected = lightSpinner.selectedItemPosition
        runTask("Envoi…") {
            selectBackend()
            val device = lights.getOrNull(selected) ?: error("Aucune ampoule disponible.")
            active.send(requireNotNull(home).id, device.id, property, value)
            refresh()
        }
    }

    private fun onProgress(onChange: (Int) -> Unit) = object : SeekBar.OnSeekBarChangeListener {
        override fun onProgressChanged(seekBar: SeekBar?, progress: Int, fromUser: Boolean) = onChange(progress)
        override fun onStartTrackingTouch(seekBar: SeekBar?) {}
        override fun onStopTrackingTouch(seekBar: SeekBar?) {}
    }
    private fun choice(parent: LinearLayout, labels: List<String>) = Spinner(this).apply {
        adapter=ArrayAdapter(this@AdvancedActivity,android.R.layout.simple_spinner_dropdown_item,labels)
        parent.addView(this,LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT,dp(48)))
    }
    private fun updateChoice(target:Spinner,labels:List<String>) {
        val selected=target.selectedItem?.toString()
        target.adapter=ArrayAdapter(this,android.R.layout.simple_spinner_dropdown_item,labels)
        target.setSelection(labels.indexOf(selected).coerceAtLeast(0))
    }
    private fun selectionListener(action: () -> Unit)=object:AdapterView.OnItemSelectedListener {
        override fun onItemSelected(parent: AdapterView<*>?,view:View?,position:Int,id:Long)=action()
        override fun onNothingSelected(parent:AdapterView<*>?)=action()
    }
    private fun updateGuideVisibility() {
        triggerDeviceFields.visibility=if(guideTrigger.selectedItemPosition==0)View.VISIBLE else View.GONE
        triggerClockFields.visibility=if(guideTrigger.selectedItemPosition==1)View.VISIBLE else View.GONE
        triggerSunFields.visibility=if(guideTrigger.selectedItemPosition>=2)View.VISIBLE else View.GONE
        conditionFields.visibility=if(guideCondition.isChecked)View.VISIBLE else View.GONE
        actionDeviceFields.visibility=if(guideAction.selectedItemPosition==0)View.VISIBLE else View.GONE
        actionRoomFields.visibility=if(guideAction.selectedItemPosition==1)View.VISIBLE else View.GONE
    }
    private fun parsedValue(input:EditText):Any {
        val value=JSONTokener(input.text.toString()).nextValue()
        require(value!=JSONObject.NULL) {"Valeur JSON requise : ${input.hint}"}
        return value
    }
    private fun scalarValue(input:EditText):Any=parsedValue(input).also {
        require(it !is JSONObject && it !is JSONArray) {"Saisissez une valeur simple pour ${input.hint}."}
    }
    private fun propertyName(input:EditText):String=input.text.toString().trim().also {
        require(Regex("[A-Za-z][A-Za-z0-9_]*").matches(it)&&it.length<=50) {"Propriété invalide : ${input.hint}."}
    }
    private fun guidedScenario():JSONObject {
        val name=guideName.text.toString().trim()
        require(name.isNotEmpty()&&name.length<=100) {"Donnez un nom de 1 à 100 caractères au scénario."}
        val trigger=when(guideTrigger.selectedItemPosition){
            0 -> JSONObject().put("kind","device.changed")
                .put("deviceId",devices.getOrNull(guideTriggerDevice.selectedItemPosition)?.id?:error("Choisissez un appareil déclencheur."))
                .put("property",propertyName(guideTriggerProperty)).put("operator","eq")
                .put("value",scalarValue(guideTriggerValue))
            1 -> JSONObject().put("kind","clock.at").put("time",guideTime.text.toString().trim().also {
                require(Regex("(?:[01][0-9]|2[0-3]):[0-5][0-9]").matches(it)) {"Heure invalide : utilisez HH:mm."}
            })
                .put("profile",listOf("all","weekday","weekend")[guideProfile.selectedItemPosition])
            else -> JSONObject().put("kind",if(guideTrigger.selectedItemPosition==2)"sunrise" else "sunset")
                .put("offsetMinutes",guideOffset.text.toString().toInt().also {require(it in -180..180) {"Décalage solaire invalide."}})
        }
        val conditions=JSONObject().put("all",JSONArray().apply { if(guideCondition.isChecked)put(JSONObject()
            .put("kind","device.value")
            .put("deviceId",devices.getOrNull(guideConditionDevice.selectedItemPosition)?.id?:error("Choisissez un capteur."))
            .put("property",propertyName(guideConditionProperty))
            .put("operator",listOf("lt","lte","gt","gte","eq")[guideConditionOperator.selectedItemPosition])
            .put("value",scalarValue(guideConditionValue).also {
                require(guideConditionOperator.selectedItemPosition==4||it is Number) {"La comparaison choisie exige un nombre."}
            })) })
        val action=when(guideAction.selectedItemPosition){
            0 -> JSONObject().put("kind","device.set")
                .put("deviceId",devices.getOrNull(guideActionDevice.selectedItemPosition)?.id?:error("Choisissez un appareil à commander."))
                .put("property",propertyName(guideActionProperty)).put("value",parsedValue(guideActionValue).also {
                    if(guideActionProperty.text.toString().trim()=="color")
                        require(it is JSONObject&&it.length()==1&&Regex("#[0-9A-Fa-f]{6}").matches(it.optString("hex"))) {"Pour color, utilisez {\"hex\":\"#RRGGBB\"}."}
                    else require(it !is JSONObject&&it !is JSONArray) {"Cette action attend une valeur simple."}
                })
            1 -> JSONObject().put("kind","room.lights")
                .put("roomId",cachedRooms.getOrNull(guideActionRoom.selectedItemPosition)?.id?:error("Choisissez une pièce."))
                .put("state",if(guideActionState.selectedItemPosition==0)"ON" else "OFF")
            else -> JSONObject().put("kind","home.lights.off")
        }
        return JSONObject().put("schemaVersion",1).put("name",name).put("enabled",guideEnabled.isChecked)
            .put("trigger",trigger).put("conditions",conditions).put("actions",JSONArray().put(action))
    }
    private fun onlyKeys(value:JSONObject,allowed:Set<String>)=value.keys().asSequence().all {it in allowed}
    private fun guidedCompatible(data:JSONObject):Boolean=runCatching {
        val trigger=data.getJSONObject("trigger")
        val conditions=data.getJSONObject("conditions")
        val all=conditions.getJSONArray("all")
        val actions=data.getJSONArray("actions")
        val triggerKind=trigger.getString("kind")
        val action=actions.getJSONObject(0)
        val actionKind=action.getString("kind")
        val triggerKeys=when(triggerKind){
            "device.changed"->setOf("kind","deviceId","property","operator","value")
            "clock.at"->setOf("kind","time","profile")
            else->setOf("kind","offsetMinutes")
        }
        val actionKeys=when(actionKind){
            "device.set"->setOf("kind","deviceId","property","value")
            "room.lights"->setOf("kind","roomId","state")
            else->setOf("kind")
        }
        data.optInt("schemaVersion")==1&&
            onlyKeys(data,setOf("schemaVersion","name","enabled","trigger","conditions","actions"))&&
            trigger.getString("kind") in listOf("device.changed","clock.at","sunrise","sunset")&&
            (triggerKind!="device.changed"||trigger.optString("operator")=="eq")&&
            onlyKeys(trigger,triggerKeys)&&onlyKeys(conditions,setOf("all"))&&
            all.length()<=1&&(all.length()==0||all.getJSONObject(0).let {
                it.optString("kind")=="device.value"&&it.optString("operator") in listOf("lt","lte","gt","gte","eq")&&
                    onlyKeys(it,setOf("kind","deviceId","property","operator","value"))})&&
            actions.length()==1&&actionKind in listOf("device.set","room.lights","home.lights.off")&&onlyKeys(action,actionKeys)
    }.getOrDefault(false)
    private fun loadGuidedScenario(data:JSONObject) {
        configEditor.setText(data.toString(2))
        val referencesAvailable=runCatching {
            val trigger=data.getJSONObject("trigger")
            val condition=data.getJSONObject("conditions").getJSONArray("all")
            val action=data.getJSONArray("actions").getJSONObject(0)
            (trigger.optString("kind")!="device.changed"||devices.any {it.id==trigger.optString("deviceId")})&&
                (condition.length()==0||devices.any {it.id==condition.getJSONObject(0).optString("deviceId")})&&
                (action.optString("kind")!="device.set"||devices.any {it.id==action.optString("deviceId")})&&
                (action.optString("kind")!="room.lights"||cachedRooms.any {it.id==action.optString("roomId")})
        }.getOrDefault(false)
        if(!guidedCompatible(data)||!referencesAvailable){
            advancedControls.visibility=View.VISIBLE
            guideSaveButton.isEnabled=false;guideSimulateButton.isEnabled=false
            guideFeedback.text="Ce scénario utilise des options avancées ou référence un appareil ou une pièce indisponible. Modifiez-le dans le JSON pour conserver tous ses paramètres."
            return
        }
        guideSaveButton.isEnabled=true;guideSimulateButton.isEnabled=true
        advancedControls.visibility=View.GONE;guideFeedback.text=""
        guideName.setText(data.optString("name"));guideEnabled.isChecked=data.optBoolean("enabled")
        val trigger=data.getJSONObject("trigger")
        guideTrigger.setSelection(listOf("device.changed","clock.at","sunrise","sunset").indexOf(trigger.getString("kind")))
        if(trigger.optString("kind")=="device.changed"){
            guideTriggerDevice.setSelection(devices.indexOfFirst {it.id==trigger.optString("deviceId")}.coerceAtLeast(0))
            guideTriggerProperty.setText(trigger.optString("property"));guideTriggerValue.setText(trigger.opt("value")?.toString()?:"")
        }
        if(trigger.optString("kind")=="clock.at"){
            guideTime.setText(trigger.optString("time"))
            guideProfile.setSelection(listOf("all","weekday","weekend").indexOf(trigger.optString("profile")).coerceAtLeast(0))
        }
        guideOffset.setText(trigger.optInt("offsetMinutes").toString())
        val all=data.getJSONObject("conditions").getJSONArray("all")
        guideCondition.isChecked=all.length()>0
        if(all.length()>0){val condition=all.getJSONObject(0)
            guideConditionDevice.setSelection(devices.indexOfFirst {it.id==condition.optString("deviceId")}.coerceAtLeast(0))
            guideConditionProperty.setText(condition.optString("property"))
            guideConditionOperator.setSelection(listOf("lt","lte","gt","gte","eq").indexOf(condition.optString("operator")).coerceAtLeast(0))
            guideConditionValue.setText(condition.opt("value")?.toString()?:"")
        }
        val action=data.getJSONArray("actions").getJSONObject(0)
        guideAction.setSelection(listOf("device.set","room.lights","home.lights.off").indexOf(action.getString("kind")))
        if(action.optString("kind")=="device.set"){
            guideActionDevice.setSelection(devices.indexOfFirst {it.id==action.optString("deviceId")}.coerceAtLeast(0))
            guideActionProperty.setText(action.optString("property"));guideActionValue.setText(action.opt("value")?.toString()?:"")
        }
        if(action.optString("kind")=="room.lights"){
            guideActionRoom.setSelection(cachedRooms.indexOfFirst {it.id==action.optString("roomId")}.coerceAtLeast(0))
            guideActionState.setSelection(if(action.optString("state")=="OFF")1 else 0)
        }
        updateGuideVisibility()
    }
    private fun saveGuidedScenario() {
        try {
            val data=guidedScenario()
            val current=requireNotNull(home)
            val id=selectedConfigId
            val suggestion=pendingSuggestion
            guideFeedback.text="Enregistrement local…"
            worker.execute {
                try {
                    val item=cache.saveLocal(current.id,"automation",data,id)
                    suggestion?.let { cache.saveLocal(current.id,"learning_decision",
                        JSONObject().put("key",it.getString("id")).put("status","accepted")
                            .put("automationId",item.id),it.getString("decisionId")) }
                    runOnUiThread { selectedConfigId=item.id;pendingSuggestion=null;guideFeedback.text="Scénario enregistré localement.";renderOffline();queueSync() }
                }catch(error:Exception){runOnUiThread {guideFeedback.text=error.message}}
            }
        }catch(error:Exception){guideFeedback.text=error.message}
    }
    private fun deviceSummary(raw:String):String=runCatching {
        val state=JSONObject(raw)
        val labels=listOf("state" to "État","brightness" to "Luminosité","temperature" to "Température",
            "humidity" to "Humidité","occupancy" to "Présence","battery" to "Batterie","position" to "Position")
        labels.filter {state.has(it.first)}.joinToString("  ·  ") { (key,label) ->
            val suffix=when(key){"temperature"->" °C";"humidity","battery","position"->" %";"brightness"->" / 254";else->""}
            val shown=if(key=="occupancy")if(state.optBoolean(key))"Oui" else "Non" else state.opt(key)
            "$label : $shown$suffix"
        }.ifBlank {"Aucune mesure récente"}
    }.getOrDefault("État indisponible")

    private fun panel(parent: LinearLayout) = LinearLayout(this).apply {
        orientation = LinearLayout.VERTICAL
        setPadding(dp(16), dp(12), dp(16), dp(12))
        background=GradientDrawable().apply {setColor(surface);cornerRadius=dp(18).toFloat();setStroke(dp(1),Color.rgb(105,49,66))}
        parent.addView(this,LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT,LinearLayout.LayoutParams.WRAP_CONTENT).apply {bottomMargin=dp(12)})
    }
    private fun text(parent: LinearLayout, content: String, size: Float) = TextView(this).apply {
        text = content; textSize = size;setTextColor(if(size>=20f) foregroundColor else secondary)
        if(size>=20f)setTypeface(null,Typeface.BOLD)
        setPadding(0, dp(if(size>=20f)16 else 8), 0, dp(8)); parent.addView(this)
    }
    private fun input(parent: LinearLayout, hintText: String) = EditText(this).apply {
        hint = hintText;setTextColor(foregroundColor);setHintTextColor(secondary)
        background=GradientDrawable().apply {setColor(Color.rgb(37,19,28));cornerRadius=dp(10).toFloat();setStroke(dp(1),Color.rgb(119,57,75))}
        setPadding(dp(12),dp(10),dp(12),dp(10))
        parent.addView(this,LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT,LinearLayout.LayoutParams.WRAP_CONTENT).apply {bottomMargin=dp(8)})
    }
    private fun button(parent: LinearLayout, label: String, action: () -> Unit) = Button(this).apply {
        text = label;isAllCaps=false;setTextColor(Color.WHITE)
        background=GradientDrawable().apply {setColor(accent);cornerRadius=dp(12).toFloat()}
        setOnClickListener { action() }
        parent.addView(this,LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT,dp(48)).apply {bottomMargin=dp(8)})
    }
    private fun dp(value:Int)=(value*resources.displayMetrics.density).toInt()

    private fun organizeHome() {
        val sections=listOf("Accueil","Éclairage","Maison","Scénarios")
        val views=(0 until homePanel.childCount).map {homePanel.getChildAt(it)}
        homePanel.removeAllViews()
        val navigation=LinearLayout(this).apply {orientation=LinearLayout.HORIZONTAL}
        val scroll=HorizontalScrollView(this).apply {isHorizontalScrollBarEnabled=false;addView(navigation)}
        homePanel.addView(scroll)
        val containers=sections.associateWith { name ->
            LinearLayout(this).apply {orientation=LinearLayout.VERTICAL;visibility=if(name=="Accueil")View.VISIBLE else View.GONE;homePanel.addView(this)}
        }
        val tabs=sections.associateWith { name ->
            Button(this).apply {
                text=name;isAllCaps=false;setTextColor(Color.WHITE)
                background=GradientDrawable().apply {setColor(if(name=="Accueil")accent else surface);cornerRadius=dp(12).toFloat()}
                navigation.addView(this,LinearLayout.LayoutParams(LinearLayout.LayoutParams.WRAP_CONTENT,dp(44)).apply {rightMargin=dp(8);bottomMargin=dp(12)})
            }
        }
        tabs.forEach { (name,tab) -> tab.setOnClickListener {
            containers.forEach { (section,container) -> container.visibility=if(section==name)View.VISIBLE else View.GONE }
            tabs.forEach { (section,button) -> button.background=GradientDrawable().apply {setColor(if(section==name)accent else surface);cornerRadius=dp(12).toFloat()} }
        } }
        var current="Accueil"
        views.forEach { view ->
            val heading=(view as? TextView)?.text?.toString()?.takeIf {it in setOf(
                "Appareils","Envoyer une action","Éclairage","Commande avancée","Dernières commandes",
                "Plan de l’appartement","Assistants de scénarios","Habitudes détectées","Configuration et scénarios")}
            current=when(heading){
                "Éclairage","Commande avancée"->"Éclairage"
                "Plan de l’appartement"->"Maison"
                "Assistants de scénarios","Habitudes détectées","Configuration et scénarios"->"Scénarios"
                "Appareils","Envoyer une action","Dernières commandes"->"Accueil"
                else->current
            }
            containers.getValue(current).addView(view)
        }
    }
    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
        handleAuthLink(intent.data)
    }

    private fun handleAuthLink(uri: Uri?) {
        if (uri?.scheme != "fr.homedomotic.mobile" || uri.host != "auth") return
        val fragment = uri.fragment.orEmpty()
        val params = Uri.parse("https://callback.invalid/?$fragment")
        val access = params.getQueryParameter("access_token").orEmpty()
        val refresh = params.getQueryParameter("refresh_token").orEmpty()
        if (access.isBlank() || refresh.isBlank()) {
            status.text = "Lien expiré ou invalide. Demandez un nouveau lien."
            return
        }
        val first = EditText(this).apply { hint = "Nouveau mot de passe"; inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_PASSWORD }
        val second = EditText(this).apply { hint = "Confirmer le mot de passe"; inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_PASSWORD }
        val fields = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; addView(first); addView(second) }
        val dialog = AlertDialog.Builder(this).setTitle("Définir le mot de passe Supabase")
            .setView(fields).setPositiveButton("Enregistrer", null)
            .setNegativeButton("Annuler", null).create()
        dialog.setOnShowListener {
            dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener {
                val password = first.text.toString()
                if (password != second.text.toString()) { second.error = "Les mots de passe ne correspondent pas."; return@setOnClickListener }
                if (password.length < 8) { first.error = "Au moins 8 caractères."; return@setOnClickListener }
                runTask("Enregistrement du mot de passe…") {
                    api.acceptEmailSession(access, refresh)
                    api.setPassword(password)
                    runOnUiThread { dialog.dismiss(); status.text = "Mot de passe enregistré. Vous pouvez vous connecter à distance." }
                }
            }
        }
        dialog.show()
    }

    override fun onDestroy() {
        connectivityCallback?.let { (getSystemService(CONNECTIVITY_SERVICE) as ConnectivityManager).unregisterNetworkCallback(it) }
        worker.shutdownNow(); super.onDestroy()
    }
}
