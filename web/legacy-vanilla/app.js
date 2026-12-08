const $=id=>document.getElementById(id);
const svgNS="http://www.w3.org/2000/svg";
let devices=[],configs=[],presets=[],selectedScenario=null,pendingSuggestion=null,draft=[],drag=null,selectedRoomId=null;
let placingDevice=false,placingAssignmentId=null,placingBusy=false;
let refreshInFlight=null,lastFullRefresh=0,lastDeviceSnapshot="",presetsLoaded=false;
function key(){return sessionStorage.getItem("localKey")||$("key").value}
async function api(path,method="GET",body){
  const response=await fetch("/api/"+path,{method,headers:{"X-Local-Key":key(),"Content-Type":"application/json"},
    body:body===undefined?undefined:JSON.stringify(body)});
  if(!response.ok)throw Error((await response.text())||response.status);
  return response.status===204||response.status===202?null:response.json();
}
function notice(message,error=false){
  const el=$("message");if(!el)return;
  el.textContent=message;el.className=error?"error":"";
  if(message)$("sessionBar")?.removeAttribute("hidden");
}
function syncSessionUi(){
  const signedIn=!!key();
  const bar=$("sessionBar"),card=$("connectCard");
  if(bar)bar.hidden=!signedIn;
  if(card)card.hidden=signedIn;
}
function options(select,items,valueName="id",labelName="name"){
  const old=select.value;
  select.replaceChildren(...items.map(item=>{const o=document.createElement("option");o.value=item[valueName];o.textContent=item[labelName];return o}));
  if(items.some(item=>item[valueName]===old))select.value=old;
}
function byKind(kind){return configs.filter(c=>c.kind===kind&&!c.deleted)}
const roleLabels={light:"Ampoule",sensor:"Capteur",plug:"Prise connectée",shutter:"Volet électrique",heater:"Chauffage",remote:"Télécommande (masquée)",other:"Autre"};
const roleSymbols={light:"A",sensor:"C",plug:"P",shutter:"V",heater:"H",remote:"T",other:"•"};
const roleOptions=[["light","Ampoule"],["sensor","Capteur"],["plug","Prise connectée"],["shutter","Volet électrique"],["heater","Chauffage"],["remote","Télécommande (masquée)"],["other","Autre"]];
const triggerMeta={
  "device.changed":{label:"Appareil",icon:"device"},
  "clock.at":{label:"Horaire",icon:"clock"},
  sunrise:{label:"Lever du soleil",icon:"sun"},
  sunset:{label:"Coucher du soleil",icon:"sunset"},
  "manual.only":{label:"Manuel",icon:"hand"},
  "network.enter":{label:"Arrivée",icon:"arrive"},
  "network.leave":{label:"Départ",icon:"leave"},
  "network.quiet_departure":{label:"Départ calme",icon:"leave"},
  "light.turned_on":{label:"Lumière",icon:"bulb"},
  "sensor.lux":{label:"Lux",icon:"lux"},
  "return.motion":{label:"Mouvement",icon:"motion"},
  "solar.check":{label:"Solaire",icon:"sun"},
  "weather.updated":{label:"Météo",icon:"sun"},
  "mode.changed":{label:"Mode",icon:"hand"}
};
const actionMeta={};
let triggerLabels=Object.fromEntries(Object.entries(triggerMeta).map(([k,v])=>[k,v.label]));
function mergeLabelTable(target,source){
  if(!source||typeof source!=="object")return;
  for(const [kind,entry] of Object.entries(source)){
    if(!entry||typeof entry!=="object")continue;
    target[kind]={...(target[kind]||{}),label:entry.label||target[kind]?.label||kind,icon:entry.icon||target[kind]?.icon||"device",card:entry.card||entry.label||kind};
  }
}
async function loadSharedLabels(){
  try{
    const response=await fetch("/labels.json",{cache:"no-cache"});
    if(!response.ok)throw Error("labels");
    const data=await response.json();
    mergeLabelTable(triggerMeta,data.triggers);
    mergeLabelTable(actionMeta,data.actions);
    triggerLabels=Object.fromEntries(Object.entries(triggerMeta).map(([k,v])=>[k,v.label]));
  }catch{/* fallbacks locaux */}
}
loadSharedLabels();
function syncAssignmentFields(){
  if(placingDevice)return;
  const deviceId=$("assignDevice").value;
  const assignment=byKind("assignment").find(a=>a.data.deviceId===deviceId);
  if(assignment){$("assignRole").value=assignment.data.role;$("assignRoom").value=assignment.data.roomId;return}
  const device=devices.find(d=>d.id===deviceId);
  if(!device)return;
  let state={};try{state=JSON.parse(device.state)}catch{}
  $("assignRole").value="brightness" in state||"color_temp" in state?"light":
    "position" in state?"shutter":
    "occupancy" in state||"presence" in state||"humidity" in state||"temperature" in state?"sensor":
    "state" in state?"plug":"other";
}
$("assignDevice").addEventListener("change",syncAssignmentFields);
function entry(parent,text,buttonLabel,action){
  const line=document.createElement("div");line.className="card row";
  const span=document.createElement("span");span.textContent=text;line.append(span);
  if(buttonLabel){const button=document.createElement("button");button.textContent=buttonLabel;button.onclick=action;line.append(button)}
  parent.append(line);return line;
}
function sendAction(deviceId,property,value,statusEl){
  if(statusEl){statusEl.textContent="Envoi…";statusEl.className=""}
  return api("actions","POST",{deviceId,property,value}).then(()=>{
    if(statusEl)statusEl.textContent="Commande publiée ; attente de l’état remonté.";
    setTimeout(()=>refresh(),1200);
  }).catch(error=>{if(statusEl){statusEl.textContent=error.message;statusEl.className="error"}else notice(error.message,true)});
}
function appendAdvancedCommand(parent,device,statusEl){
  const advanced=document.createElement("details");advanced.className="device-advanced";
  const summary=document.createElement("summary");summary.textContent="Commande avancée";
  const property=document.createElement("input");property.placeholder="Propriété";property.setAttribute("aria-label","Propriété Zigbee");
  const value=document.createElement("input");value.placeholder='Valeur JSON (ex. "ON")';value.setAttribute("aria-label","Valeur JSON");
  const button=document.createElement("button");button.type="button";button.textContent="Envoyer";
  button.onclick=()=>{try{sendAction(device.id,property.value,JSON.parse(value.value),statusEl)}catch{statusEl.textContent="Valeur JSON invalide.";statusEl.className="error"}};
  advanced.append(summary,property,value,button);parent.append(advanced);
}
function binaryCapabilityLabel(property,value){
  const lightish=["state"].includes(property);
  if(lightish)return({ON:"Allumer",OFF:"Éteindre",OPEN:"Ouvrir",CLOSE:"Fermer",STOP:"Stop"}[value]||value);
  return({ON:"Activé",OFF:"Désactivé",true:"Activé",false:"Désactivé",OPEN:"Ouvrir",CLOSE:"Fermer",STOP:"Stop"}[value]||value);
}
function appendGenericCapability(parent,capability,device,statusEl){
  const property=capability.property;if(!property)return;
  const state=HomeProfiles.parseState(device);
  const current=state[property];
  const line=document.createElement("div");line.className="device-control-row";
  const label=document.createElement("span");
  label.textContent=HomeProfiles.propertyLabel(property);line.append(label);
  if(capability.type==="binary"||capability.type==="enum"){
    for(const value of capability.values||[]){
      const button=document.createElement("button");button.type="button";
      const active=String(current)===String(value)||(current===true&&value==="ON")||(current===false&&value==="OFF");
      button.className=active?"":"room-edit";
      button.textContent=binaryCapabilityLabel(property,value);
      button.onclick=()=>sendAction(device.id,property,value,statusEl);line.append(button);
    }
  }else if(capability.type==="numeric"){
    const range=HomeProfiles.capabilityUiRange(capability,current);
    const input=document.createElement("input");input.type="range";
    input.min=range.min;input.max=range.max;input.step=range.step;
    const start=current!=null&&current!==""?Number(current):range.min;
    input.value=Number.isFinite(start)?start:range.min;
    const readout=document.createElement("small");
    const refreshReadout=()=>{readout.textContent=HomeProfiles.formatCapabilityValue(property,input.value,capability.unit)};
    refreshReadout();
    input.oninput=refreshReadout;
    input.onchange=()=>{
      const raw=Number(input.value);
      const value=range.step<1?raw:Math.round(raw);
      sendAction(device.id,property,value,statusEl);
    };
    line.append(readout,input);
  }else return;
  parent.append(line);
}
function renderProfileControls(container,profile,{compact=false}={}){
  const device=profile.device;
  const statusEl=document.createElement("small");statusEl.setAttribute("role","status");
  if(profile.estimated){const note=document.createElement("small");note.textContent="Contrôles estimés depuis l’état de l’appareil.";container.append(note)}
  if(profile.kind==="light"){
    if(profile.canPower){
      const row=document.createElement("div");row.className="device-control-row";
      const on=document.createElement("button");on.type="button";on.textContent=profile.powerOn===true?"Allumée":"Allumer";
      on.onclick=()=>sendAction(device.id,"state","ON",statusEl);
      const off=document.createElement("button");off.type="button";off.className="room-edit";off.textContent="Éteindre";
      off.onclick=()=>sendAction(device.id,"state","OFF",statusEl);
      row.append(on,off);container.append(row);
    }
    if(profile.canBrightness){
      const row=document.createElement("div");row.className="device-control-row";
      const label=document.createElement("span");
      const slider=document.createElement("input");slider.type="range";slider.min=1;slider.max=100;
      slider.value=profile.brightnessPct??80;
      label.textContent="Luminosité · "+slider.value+" %";
      slider.oninput=()=>{label.textContent="Luminosité · "+slider.value+" %"};
      slider.onchange=()=>sendAction(device.id,"brightness",HomeProfiles.pctToBrightness(Number(slider.value)),statusEl);
      row.append(label,slider);container.append(row);
    }
    if(profile.canColorTemp||profile.canColor){
      const modes=document.createElement("div");modes.className="device-control-row profile-modes";
      let mode=profile.colorMode==="xy"||profile.colorMode==="hs"?1:0;
      const whiteBtn=document.createElement("button");whiteBtn.type="button";whiteBtn.textContent="Blanc";
      const colorBtn=document.createElement("button");colorBtn.type="button";colorBtn.className="room-edit";colorBtn.textContent="Couleur";
      const body=document.createElement("div");
      const renderMode=()=>{
        body.replaceChildren();
        whiteBtn.className=mode===0?"":"room-edit";colorBtn.className=mode===1?"":"room-edit";
        if(mode===0&&profile.canColorTemp){
          const row=document.createElement("div");row.className="device-control-row";
          const warmth=document.createElement("input");warmth.type="range";warmth.min=153;warmth.max=370;
          warmth.value=profile.colorTempMired??300;
          const label=document.createElement("span");label.textContent="Chaleur · "+HomeProfiles.colorTempLabel(Number(warmth.value));
          warmth.oninput=()=>{label.textContent="Chaleur · "+HomeProfiles.colorTempLabel(Number(warmth.value))};
          warmth.onchange=()=>sendAction(device.id,"color_temp",Number(warmth.value),statusEl);
          const presets=document.createElement("div");presets.className="device-control-row";
          [[153,"Lecture"],[250,"Neutre"],[370,"Détente"]].forEach(([value,title])=>{
            const b=document.createElement("button");b.type="button";b.className="room-edit";b.textContent=title;
            b.onclick=()=>{warmth.value=value;label.textContent="Chaleur · "+HomeProfiles.colorTempLabel(value);sendAction(device.id,"color_temp",value,statusEl)};
            presets.append(b);
          });
          row.append(label,warmth);body.append(row,presets);
        }
        if(mode===1&&profile.canColor){
          const row=document.createElement("div");row.className="device-control-row";
          const picker=document.createElement("input");picker.type="color";picker.value=profile.colorHex||"#FFAA66";
          picker.onchange=()=>sendAction(device.id,"color",{hex:picker.value},statusEl);
          const apply=document.createElement("button");apply.type="button";apply.textContent="Appliquer la couleur";
          apply.onclick=()=>sendAction(device.id,"color",{hex:picker.value},statusEl);
          row.append(picker,apply);body.append(row);
        }
      };
      whiteBtn.onclick=()=>{if(profile.canColorTemp){mode=0;renderMode()}};
      colorBtn.onclick=()=>{if(profile.canColor){mode=1;renderMode()}};
      if(profile.canColorTemp)modes.append(whiteBtn);
      if(profile.canColor)modes.append(colorBtn);
      container.append(modes,body);renderMode();
    }
    if(!compact)profile.advanced.forEach(c=>appendGenericCapability(container,c,device,statusEl));
  }else if(profile.kind==="cover"){
    if(profile.canState){
      const row=document.createElement("div");row.className="device-control-row";
      [["OPEN","Ouvrir"],["STOP","Stop"],["CLOSE","Fermer"]].forEach(([value,title])=>{
        if(profile.stateValues.length&&!profile.stateValues.includes(value)&&value!=="STOP")return;
        const b=document.createElement("button");b.type="button";b.className=profile.state===value?"":"room-edit";b.textContent=title;
        b.onclick=()=>sendAction(device.id,"state",value,statusEl);row.append(b);
      });
      container.append(row);
    }
    if(profile.canPosition){
      const row=document.createElement("div");row.className="device-control-row";
      const slider=document.createElement("input");slider.type="range";slider.min=0;slider.max=100;slider.value=profile.position??50;
      const label=document.createElement("span");const caption=profile.closureScale?"Fermeture demandée":"Position";label.textContent=caption+" · "+slider.value+" %";
      slider.oninput=()=>{label.textContent=caption+" · "+slider.value+" %"};
      slider.onchange=()=>sendAction(device.id,"position",Number(slider.value),statusEl);
      row.append(label,slider);container.append(row);
    }
    if(profile.canTilt){
      const row=document.createElement("div");row.className="device-control-row";
      const slider=document.createElement("input");slider.type="range";slider.min=0;slider.max=100;slider.value=profile.tilt??50;
      const label=document.createElement("span");label.textContent="Lames · "+slider.value+" %";
      slider.oninput=()=>{label.textContent="Lames · "+slider.value+" %"};
      slider.onchange=()=>sendAction(device.id,"tilt",Number(slider.value),statusEl);
      row.append(label,slider);container.append(row);
    }
    if(!compact)profile.advanced.forEach(c=>appendGenericCapability(container,c,device,statusEl));
  }else if(profile.kind==="switch"){
    const row=document.createElement("div");row.className="device-control-row";
    const on=document.createElement("button");on.type="button";on.textContent=profile.powerOn===true?"Allumée":"Allumer";
    on.onclick=()=>sendAction(device.id,"state","ON",statusEl);
    const off=document.createElement("button");off.type="button";off.className="room-edit";off.textContent="Éteindre";
    off.onclick=()=>sendAction(device.id,"state","OFF",statusEl);
    row.append(on,off);container.append(row);
    if(!compact)profile.advanced.forEach(c=>appendGenericCapability(container,c,device,statusEl));
  }else if(profile.kind==="sensor"){
    const grid=document.createElement("div");grid.className="sensor-readings";
    const add=(label,value)=>{if(value==null)return;const line=document.createElement("div");line.className="sensor-reading";
      line.innerHTML="<span>"+label+"</span><strong>"+value+"</strong>";grid.append(line)};
    add("Température",profile.temperature!=null?HomeProfiles.formatNumber(profile.temperature)+" °C":null);
    add("Humidité",profile.humidity!=null?HomeProfiles.formatNumber(profile.humidity)+" %":null);
    add("Luminosité",profile.illuminance!=null?HomeProfiles.formatNumber(profile.illuminance)+" lx":null);
    add("Présence",profile.occupancy===true?"Détectée":profile.occupancy===false?"Absente":null);
    add("Batterie",profile.battery!=null?profile.battery+" %":null);
    if(profile.batteryLow){const warn=document.createElement("small");warn.className="error";warn.textContent="Batterie faible";grid.append(warn)}
    if(profile.tamper){const warn=document.createElement("small");warn.className="error";warn.textContent="Capteur altéré";grid.append(warn)}
    container.append(grid);
    if(!compact&&profile.advanced?.length){
      const title=document.createElement("p");title.className="device-settings-title";title.textContent="Réglages";
      container.append(title);
      HomeProfiles.sortWritable(profile.advanced).forEach(c=>appendGenericCapability(container,c,device,statusEl));
    }
  }else{
    if(!profile.writable.length){const info=document.createElement("small");info.textContent="Cet appareil n’expose pas de commande. Ses mesures restent consultables.";container.append(info)}
    profile.writable.forEach(c=>appendGenericCapability(container,c,device,statusEl));
  }
  if(!compact&&profile.kind!=="sensor")appendAdvancedCommand(container,device,statusEl);
  container.append(statusEl);
}
function accentGlyph(kind){
  const svg=document.createElementNS(svgNS,"svg");
  svg.setAttribute("viewBox","0 0 24 24");svg.setAttribute("aria-hidden","true");svg.classList.add("accent-glyph");
  const path=document.createElementNS(svgNS,"path");
  path.setAttribute("fill","currentColor");
  path.setAttribute("d",({
    light:"M9 21h6v-1.5H9V21zm3-19a6 6 0 00-3.3 10.9c.7.5 1.1 1.2 1.2 2V17h4.2v-2.1c.1-.8.5-1.5 1.2-2A6 6 0 0012 2zm0 2a4 4 0 012.7 6.9c-.9.7-1.5 1.7-1.6 2.8h-2.2c-.1-1.1-.7-2.1-1.6-2.8A4 4 0 0112 4z",
    sensor:"M12 4a8 8 0 018 8h-2a6 6 0 10-6 6v2a8 8 0 010-16zm0 4a4 4 0 014 4h-2a2 2 0 10-2 2v2a4 4 0 010-8z",
    cover:"M4 6h16v2H4V6zm0 5h16v2H4v-2zm0 5h16v2H4v-2z",
    switch:"M13 2L4 14h7l-1 8 10-14h-7l0-6z",
    remote:"M8 4h8a2 2 0 012 2v12a2 2 0 01-2 2H8a2 2 0 01-2-2V6a2 2 0 012-2zm4 12a1.5 1.5 0 100-3 1.5 1.5 0 000 3z",
    generic:"M12 6a2 2 0 110 4 2 2 0 010-4zm0 6a2 2 0 110 4 2 2 0 010-4z"
  })[kind]||"M12 6a2 2 0 110 4 2 2 0 010-4zm0 6a2 2 0 110 4 2 2 0 010-4z");
  svg.append(path);return svg;
}
function vectorIcon(name,className="action-icon"){
  const paths={
    edit:"M3 17.25V21h3.75L17.81 9.94l-3.75-3.75L3 17.25zM20.71 7.04a1 1 0 000-1.41l-2.34-2.34a1 1 0 00-1.41 0l-1.83 1.83 3.75 3.75 1.83-1.83z",
    play:"M8 5v14l11-7L8 5z",
    copy:"M16 1H4c-1.1 0-2 .9-2 2v14h2V3h12V1zm3 4H8c-1.1 0-2 .9-2 2v14c0 1.1.9 2 2 2h11c1.1 0 2-.9 2-2V7c0-1.1-.9-2-2-2zm0 16H8V7h11v14z",
    trash:"M6 19c0 1.1.9 2 2 2h8c1.1 0 2-.9 2-2V7H6v12zM19 4h-3.5l-1-1h-5l-1 1H5v2h14V4z",
    power:"M13 3h-2v10h2V3zm4.83 2.17l-1.42 1.42A6.99 6.99 0 0119 12c0 3.87-3.13 7-7 7s-7-3.13-7-7c0-2.76 1.61-5.14 3.92-6.25L7.5 4.33C4.82 5.81 3 8.66 3 12c0 4.97 4.03 9 9 9s9-4.03 9-9c0-3.34-1.82-6.19-4.17-7.83z",
    device:"M4 6h16v2H4V6zm0 5h16v2H4v-2zm0 5h16v2H4v-2z",
    clock:"M12 2a10 10 0 100 20 10 10 0 000-20zm1 11H7v-2h4V6h2v7z",
    sun:"M12 7a5 5 0 100 10 5 5 0 000-10zm0-5h2v3h-2V2zm0 17h2v3h-2v-3zM2 11h3v2H2v-2zm17 0h3v2h-3v-2zM5.6 4.2l2.1 2.1-1.4 1.4-2.1-2.1 1.4-1.4zm12.7 12.7l2.1 2.1-1.4 1.4-2.1-2.1 1.4-1.4zM18.4 4.2l1.4 1.4-2.1 2.1-1.4-1.4 2.1-2.1zM5.6 17l1.4 1.4-2.1 2.1-1.4-1.4L5.6 17z",
    sunset:"M12 5l1.5 4H18l-3.5 2.5L16 16l-4-2.5L8 16l1.5-4.5L6 9h4.5L12 5zm-7 14h14v2H5v-2z",
    hand:"M12 2a2 2 0 012 2v6h1V5a2 2 0 114 0v8.5c0 3.04-2.46 5.5-5.5 5.5H11A4.5 4.5 0 016.5 14V9a2 2 0 114 0v3h1V4a2 2 0 012-2z",
    arrive:"M12 2l7 7h-4v7h-6v-7H5l7-7zm-7 18h14v2H5v-2z",
    leave:"M12 9l-7 7h4v7h6v-7h4l-7-7zM5 2h14v2H5V2z",
    bulb:"M9 21h6v-1.5H9V21zm3-19a6 6 0 00-3.3 10.9c.7.5 1.1 1.2 1.2 2V17h4.2v-2.1c.1-.8.5-1.5 1.2-2A6 6 0 0012 2z",
    lux:"M12 4a8 8 0 018 8h-2a6 6 0 10-6 6v2a8 8 0 010-16zm0 4a4 4 0 014 4h-2a2 2 0 10-2 2v2a4 4 0 010-8z",
    motion:"M12 2a3 3 0 110 6 3 3 0 010-6zM9 9h6l2 4-2 1-1-2h-2l1 8H9l1-8H8l-1 2-2-1 2-4z",
    cover:"M4 6h16v2H4V6zm0 5h16v2H4v-2zm0 5h16v2H4v-2z"
  };
  const svg=document.createElementNS(svgNS,"svg");
  svg.setAttribute("viewBox","0 0 24 24");svg.setAttribute("aria-hidden","true");svg.classList.add(className);
  const path=document.createElementNS(svgNS,"path");
  path.setAttribute("fill","currentColor");
  path.setAttribute("d",paths[name]||paths.device);
  svg.append(path);return svg;
}
function actionIcon(name){return vectorIcon(name,"action-icon")}
function iconButton(label,icon,className,onclick){
  const button=document.createElement("button");button.type="button";
  button.className="icon-btn"+(className?" "+className:"");
  button.title=label;button.setAttribute("aria-label",label);
  button.append(actionIcon(icon));button.onclick=onclick;return button;
}
function triggerBadge(kind){
  const meta=triggerMeta[kind]||{label:"Scénario",icon:"device"};
  const badge=document.createElement("span");badge.className="scenario-badge";
  badge.append(vectorIcon(meta.icon,"scenario-badge-icon"),document.createTextNode(meta.label));
  return badge;
}
function isArchivedScenario(item){
  const name=item?.data?.name||"";
  return item?.data?.enabled===false||name.startsWith("[archivé]");
}
function lightCardBackground(profile,offline){
  if(offline||profile.powerOn===false)return "linear-gradient(145deg,#1a1418,#241922)";
  const color=profile.accent||HomeProfiles.kindAccents.light;
  const pct=Math.max(0.18,Math.min(1,(profile.brightnessPct??70)/100));
  const alpha=Math.round(40+pct*140).toString(16).padStart(2,"0");
  return `linear-gradient(145deg, ${color}${alpha} 0%, #241922 ${55+pct*25}%)`;
}
async function saveDeviceRole(deviceId,role){
  const assignment=byKind("assignment").find(a=>a.data.deviceId===deviceId);
  const rooms=byKind("room");
  if(assignment){
    await saveConfig("assignment",{...assignment.data,role},assignment.id);
    return;
  }
  if(!rooms.length)throw Error("Créez d’abord une pièce sur le plan pour classer cet appareil.");
  await saveConfig("assignment",{deviceId,roomId:rooms[0].id,role},null);
}
function openDeviceDialog(profile,roleHint){
  const body=$("deviceDialogBody");body.replaceChildren();
  const device=profile.device;
  const currentRole=roleHint||HomeProfiles.deviceRole(configs,device.id)||"other";
  const head=document.createElement("div");head.className="device-dialog-head";
  const accent=document.createElement("div");accent.className="device-accent dialog-accent";
  accent.style.background=profile.accent||"#7ADBCB";accent.append(accentGlyph(profile.kind));
  const titles=document.createElement("div");
  const title=document.createElement("h3");title.textContent=device.name;
  const summary=document.createElement("p");summary.textContent=profile.summary;summary.dataset.summaryFor=device.id;
  titles.append(title,summary);head.append(accent,titles);
  const typeRow=document.createElement("div");typeRow.className="device-type-row";
  const typeLabel=document.createElement("label");typeLabel.textContent="Type d’appareil";typeLabel.htmlFor="deviceRoleSelect";
  const typeSelect=document.createElement("select");typeSelect.id="deviceRoleSelect";
  roleOptions.forEach(([value,label])=>{const o=document.createElement("option");o.value=value;o.textContent=label;typeSelect.append(o)});
  typeSelect.value=roleLabels[currentRole]?currentRole:"other";
  typeSelect.onchange=async()=>{
    try{
      await saveDeviceRole(device.id,typeSelect.value);
      $("deviceDialog").close();
      await refresh(true);
      notice(typeSelect.value==="remote"?"Appareil masqué de l’accueil.":"Type d’appareil mis à jour.");
    }catch(error){notice(error.message,true);typeSelect.value=currentRole}
  };
  typeRow.append(typeLabel,typeSelect);
  const controls=document.createElement("div");controls.className="device-controls device-controls-sheet";
  if(profile.kind!=="remote")renderProfileControls(controls,profile,{compact:false});
  else{const info=document.createElement("small");info.textContent="Les télécommandes sont masquées de l’accueil. Changez le type ci-dessus pour les réafficher.";controls.append(info)}
  const manage=document.createElement("details");manage.className="device-manage";
  const manageSummary=document.createElement("summary");manageSummary.textContent="Gérer l’appareil";
  const actions=document.createElement("div");actions.className="device-dialog-actions";
  const renameButton=document.createElement("button");renameButton.type="button";renameButton.className="room-edit";renameButton.textContent="Renommer";
  renameButton.onclick=async()=>{
    const name=prompt("Nom de l’appareil",device.name);if(!name)return;
    try{await api("devices/"+encodeURIComponent(device.id)+"/name","PUT",{name});$("deviceDialog").close();await refresh(true);notice("Appareil renommé.")}
    catch(error){notice(error.message,true)}
  };
  const removeButton=document.createElement("button");removeButton.type="button";removeButton.className="danger";removeButton.textContent="Supprimer l’appareil";
  removeButton.onclick=async()=>{
    if(!confirm("Supprimer « "+device.name+" » ? L’appareil sera oublié du réseau Zigbee et retiré de la maison."))return;
    try{await api("devices/"+encodeURIComponent(device.id),"DELETE");$("deviceDialog").close();await refresh(true);notice("Appareil supprimé.")}
    catch(error){notice(error.message,true)}
  };
  actions.append(renameButton,removeButton);manage.append(manageSummary,actions);
  body.append(head,typeRow,controls,manage);
  $("deviceDialog").showModal();
}
function homeCardToggle(profile){
  if(profile.kind==="light"&&profile.canPower){
    const next=profile.powerOn===true?"OFF":"ON";
    return{property:"state",value:next,label:(next==="OFF"?"Éteindre":"Allumer")+" "+profile.device.name};
  }
  if(profile.kind==="switch"&&(profile.writable?.some(c=>c.property==="state")||"state" in (profile.state||{})||profile.powerOn!=null)){
    const next=profile.powerOn===true?"OFF":"ON";
    return{property:"state",value:next,label:(next==="OFF"?"Éteindre":"Allumer")+" "+profile.device.name};
  }
  if(profile.kind==="cover"&&profile.canState){
    const values=profile.stateValues||[];
    const openOk=!values.length||values.includes("OPEN");
    const closeOk=!values.length||values.includes("CLOSE");
    if(!openOk||!closeOk)return null;
    const closed=profile.state==="CLOSE"||(profile.position!=null&&profile.position>=90);
    const next=closed?"OPEN":"CLOSE";
    return{property:"state",value:next,label:(next==="CLOSE"?"Fermer":"Ouvrir")+" "+profile.device.name};
  }
  return null;
}
function createHomeCard(item){
  const {device,profile,role}=item;
  const dialogSummary=$("deviceDialogBody").querySelector("[data-summary-for]");
  if(dialogSummary?.dataset.summaryFor===device.id)dialogSummary.textContent=profile.summary;
  const offline=device.availability==="offline";
  const uncertain=device.availability!=="online"||device.stateFresh===false;
  const card=document.createElement("article");
  card.className="card device-card home-card home-card--"+profile.kind+(offline?" home-card--offline":"");
  if(profile.kind==="light")card.style.background=lightCardBackground(profile,offline);
  else card.style.setProperty("--kind-accent",profile.accent||HomeProfiles.kindAccents[profile.kind]||"#9A7B8C");
  const top=document.createElement("div");top.className="device-top";
  const icon=document.createElement("button");icon.type="button";icon.className="device-accent";
  icon.style.background=offline?"#5A6470":(profile.accent||"#7ADBCB");
  const toggle=homeCardToggle(profile);
  icon.setAttribute("aria-label",toggle?toggle.label:"Détail de "+device.name);
  icon.title=toggle?toggle.label:"Ouvrir le détail";
  icon.append(accentGlyph(profile.kind));
  icon.onclick=event=>{
    event.stopPropagation();
    if(toggle){sendAction(device.id,toggle.property,toggle.value);return}
    openDeviceDialog(profile,role);
  };
  const nameBox=document.createElement("div");nameBox.className="device-identity";
  const name=document.createElement("strong");name.className="device-name";name.textContent=device.name;
  const summary=document.createElement("small");summary.className="device-summary"+(offline?" offline":"");
  summary.textContent=profile.summary;
  nameBox.append(name,summary);nameBox.onclick=()=>openDeviceDialog(profile,role);
  const meta=document.createElement("span");meta.className="home-card-meta";
  if(offline){meta.classList.add("offline");meta.title="Hors ligne";meta.textContent="·";}
  else if(uncertain&&device.availability!=="online"){meta.classList.add("unknown");meta.title="Disponibilité inconnue";meta.textContent="?";}
  else if(device.stateFresh===false){meta.classList.add("unknown");meta.title="État à confirmer";meta.textContent="~";}
  else{meta.classList.add("online");meta.title="En ligne";meta.textContent="›";}
  meta.onclick=()=>openDeviceDialog(profile,role);
  top.append(icon,nameBox,meta);card.append(top);
  if(device.powerProbablyCut){const note=document.createElement("small");note.textContent="Alimentation probablement coupée";card.append(note)}
  return card;
}
async function setRoomLights(roomId,power){
  const sectionItems=HomeProfiles.buildRoomSections(devices,configs)
    .find(s=>s.roomId===roomId)?.items||[];
  const lights=sectionItems.filter(i=>i.profile.kind==="light"&&i.profile.canPower);
  for(const item of lights)await api("actions","POST",{deviceId:item.device.id,property:"state",value:power});
  notice(lights.length?("Commande envoyée à "+lights.length+" lumière(s)."):"Aucune lumière dans cette pièce.");
  setTimeout(()=>refresh(),1000);
}
function renderHome(){
  const root=$("homeRooms");if(!root)return;
  root.replaceChildren();
  const pinned=byKind("automation").filter(a=>a.data.enabled&&!isArchivedScenario(a)&&a.data.trigger?.kind==="manual.only").slice(0,8);
  if(pinned.length){
    const sc=document.createElement("section");sc.className="room-section";
    const h=document.createElement("h3");h.textContent="Scénarios";
    const pills=document.createElement("div");pills.className="scenario-pills";
    pinned.forEach(item=>{
      const b=document.createElement("button");b.type="button";b.className="scenario-pill";b.textContent=item.data.name||"Scénario";
      b.onclick=()=>runScenarioManual(item);pills.append(b);
    });
    sc.append(h,pills);root.append(sc);
  }
  if(!devices.length){
    const empty=document.createElement("div");empty.className="empty-state";
    empty.innerHTML="Aucun appareil pour le moment.<br><a href=\"#plus\">Associer un appareil depuis Plus</a> ou placez-les sur le plan.";
    root.append(empty);return;
  }
  const sections=HomeProfiles.buildRoomSections(devices,configs);
  sections.forEach(section=>{
    const block=document.createElement("section");block.className="room-section";
    const heading=document.createElement("div");heading.className="section-heading";
    const titleBox=document.createElement("div");
    const title=document.createElement("h3");title.textContent=section.name;titleBox.append(title);
    if(!section.roomId){const hint=document.createElement("p");hint.textContent="Placez ces appareils sur le plan pour les classer par pièce.";titleBox.append(hint)}
    heading.append(titleBox);
    if(section.roomId&&section.items.some(i=>i.profile.kind==="light")){
      const off=document.createElement("button");off.type="button";off.className="room-edit ghost-action";off.textContent="Tout éteindre";
      off.onclick=()=>setRoomLights(section.roomId,"OFF");heading.append(off);
    }
    const grid=document.createElement("div");grid.className="grid home-device-grid";
    section.items.forEach(item=>grid.append(createHomeCard(item)));
    block.append(heading,grid);root.append(block);
  });
}
async function saveConfig(kind,data,id){
  const result=await api(id?"config/"+id:"config",id?"PUT":"POST",{kind,data});
  await refresh(true);return result;
}
async function removeConfig(id){await api("config/"+id,"DELETE");await refresh(true)}
async function refresh(force=false){
  if(!key())return;
  if(refreshInFlight){await refreshInFlight;if(force)return refresh(true);return}
  const full=force||Date.now()-lastFullRefresh>30000;
  refreshInFlight=(async()=>{try{
    const [status,ds,factRows,cs,ps]=await Promise.all([
      api("status"),api("devices"),api("facts"),full?api("config"):null,
      !presetsLoaded?api("presets"):null]);
    const facts=Object.fromEntries(factRows.map(x=>[x.key,x.value]));
    devices=ds;if(cs){configs=cs;lastFullRefresh=Date.now()}
    if(ps){presets=ps;presetsLoaded=true}
    $("status").replaceChildren();
    const connection=document.createElement("span");connection.className="status-pill"+(status.mqttConnected?"":" offline");
    connection.textContent="Zigbee "+(status.mqttConnected?"connecté":"hors ligne");
    const cloud=document.createElement("span");cloud.className="status-pill"+(status.cloudEnabled?"":" unknown");
    cloud.textContent="Relais distant "+(status.cloudEnabled?"activé":"désactivé");
    $("status").append(connection,cloud);
    syncSessionUi();
    lastDeviceSnapshot=JSON.stringify(ds);
    ["assignDevice","actionDevice"].forEach(id=>options($(id),ds));
    ["guideDevice","guideConditionDeviceId","guideActionDeviceId","guideWaitDeviceId"].forEach(id=>options($(id),ds));
    const rooms=byKind("room");
    if(full){
      options($("assignRoom"),rooms.map(r=>({id:r.id,name:r.data.name})));
      options($("guideActionRoomId"),rooms.map(r=>({id:r.id,name:r.data.name})));
      renderRooms();renderPresets();renderScenarios();
      renderLearning(facts["learning:suggestions"]?.suggestions||[]);
      options($("guideWaitNetworkId"),byKind("network_device").map(n=>({id:n.id,name:n.data.name||n.id})));
      syncMetricDevices();
    }
    renderHome();
    renderNetwork(facts.network_discovered||[],facts);renderSettings(facts.weather,facts.sun,full);
    if(full)await renderOpsPanels();
  }catch(error){notice(error.message,true)}})();
  try{await refreshInFlight}finally{refreshInFlight=null}
}
function formatLocal(iso){
  try{return new Date(iso).toLocaleString("fr-FR",{timeZone:"Europe/Berlin",dateStyle:"short",timeStyle:"short"})}
  catch{return iso||""}
}
function formatAxisTick(date,hours){
  try{
    return new Date(date).toLocaleString("fr-FR",{
      timeZone:"Europe/Berlin",
      ...(hours<=48
        ?{weekday:"short",hour:"2-digit",minute:"2-digit"}
        :{day:"2-digit",month:"2-digit",hour:"2-digit"})
    });
  }catch{return ""}
}
function formatMetricTip(iso){
  try{
    return new Date(iso).toLocaleString("fr-FR",{
      timeZone:"Europe/Berlin",weekday:"long",day:"numeric",month:"long",hour:"2-digit",minute:"2-digit"
    });
  }catch{return iso||""}
}
const metricUnits={temperature:"°C",humidity:"%",illuminance:"lx"};
let metricSelection=null;
async function loadMetricChart(){
  const box=$("metricChart"),tip=$("metricTip"),deviceId=$("metricDevice")?.value;
  if(!box||!deviceId){if(box)box.textContent="Choisissez un capteur.";return}
  const property=$("metricProperty").value,hours=Number($("metricHours").value||168);
  tip.textContent="Chargement…";box.replaceChildren();metricSelection=null;
  try{
    const rows=(await api("devices/"+encodeURIComponent(deviceId)+"/history?hours="+hours))
      .filter(r=>r.property===property&&r.lastValue!=null)
      .sort((a,b)=>new Date(a.bucketStart)-new Date(b.bucketStart));
    if(!rows.length){tip.textContent="Aucune valeur pour cette mesure.";box.textContent="Pas de données.";return}
    const end=Date.now(),start=end-hours*3600*1000;
    const values=rows.map(r=>Number(r.lastValue));
    const lo=Math.min(...values,...rows.map(r=>r.minValue).filter(v=>v!=null).map(Number));
    const hi=Math.max(...values,...rows.map(r=>r.maxValue).filter(v=>v!=null).map(Number));
    const span=Math.max(hi-lo,0.5),upper=hi+span*0.1,lower=lo-span*0.1;
    const W=720,H=260,padL=44,padR=12,padT=16,padB=42;
    const plotW=W-padL-padR,plotH=H-padT-padB;
    const xOf=t=>padL+((t-start)/(end-start))*plotW;
    const yOf=v=>padT+((upper-v)/(upper-lower))*plotH;
    const svg=document.createElementNS("http://www.w3.org/2000/svg","svg");
    svg.setAttribute("viewBox","0 0 "+W+" "+H);svg.setAttribute("class","metric-svg");
    const axis=document.createElementNS(svg.namespaceURI,"line");
    axis.setAttribute("x1",padL);axis.setAttribute("x2",W-padR);axis.setAttribute("y1",padT+plotH);axis.setAttribute("y2",padT+plotH);
    axis.setAttribute("class","metric-axis");svg.append(axis);
    const tickCount=hours<=24?4:hours<=168?6:5;
    for(let i=0;i<=tickCount;i++){
      const t=start+(end-start)*i/tickCount,x=xOf(t);
      const tick=document.createElementNS(svg.namespaceURI,"line");
      tick.setAttribute("x1",x);tick.setAttribute("x2",x);tick.setAttribute("y1",padT+plotH);tick.setAttribute("y2",padT+plotH+6);
      tick.setAttribute("class","metric-axis");svg.append(tick);
      const label=document.createElementNS(svg.namespaceURI,"text");
      label.setAttribute("x",x);label.setAttribute("y",H-10);label.setAttribute("text-anchor","middle");
      label.setAttribute("class","metric-tick");label.textContent=formatAxisTick(t,hours);svg.append(label);
    }
    [[lo,"start"],[hi,"end"]].forEach(([v,anchor],idx)=>{
      const label=document.createElementNS(svg.namespaceURI,"text");
      label.setAttribute("x",8);label.setAttribute("y",idx?padT+12:padT+plotH);
      label.setAttribute("class","metric-tick");label.textContent=Number(v).toFixed(1)+" "+(metricUnits[property]||"");
      svg.append(label);
    });
    let d="";
    rows.forEach((row,i)=>{
      const x=xOf(new Date(row.bucketStart).getTime()),y=yOf(Number(row.lastValue));
      d+=(i?" L ":"M ")+x+" "+y;
    });
    const path=document.createElementNS(svg.namespaceURI,"path");
    path.setAttribute("d",d);path.setAttribute("class","metric-line");svg.append(path);
    rows.forEach(row=>{
      const x=xOf(new Date(row.bucketStart).getTime()),y=yOf(Number(row.lastValue));
      const dot=document.createElementNS(svg.namespaceURI,"circle");
      dot.setAttribute("cx",x);dot.setAttribute("cy",y);dot.setAttribute("r",4);dot.setAttribute("class","metric-dot");
      dot.addEventListener("click",()=>{
        metricSelection=row;
        tip.textContent=formatMetricTip(row.bucketStart)+" · "+row.lastValue+" "+(metricUnits[property]||"");
        svg.querySelectorAll(".metric-dot--active").forEach(n=>n.classList.remove("metric-dot--active"));
        dot.classList.add("metric-dot--active");
      });
      svg.append(dot);
    });
    box.append(svg);
    tip.textContent="Touchez un point pour afficher le jour et l’heure (Europe/Berlin).";
  }catch(e){tip.textContent=e.message;box.textContent=""}
}
function syncMetricDevices(){
  const sel=$("metricDevice");if(!sel)return;
  const preferred=sel.value;
  const candidates=devices.filter(d=>{
    const s=d.state||{};return s.temperature!=null||s.humidity!=null||s.illuminance!=null;
  });
  options(sel,candidates.length?candidates:devices);
  if(preferred&&[...sel.options].some(o=>o.value===preferred))sel.value=preferred;
}
function formatRelative(iso){
  try{
    const d=new Date(iso);
    const fmt=new Intl.DateTimeFormat("fr-FR",{timeZone:"Europe/Berlin",year:"numeric",month:"2-digit",day:"2-digit",hour:"numeric",minute:"2-digit",hour12:false});
    const parts=Object.fromEntries(fmt.formatToParts(d).filter(p=>p.type!=="literal").map(p=>[p.type,p.value]));
    const todayParts=Object.fromEntries(fmt.formatToParts(new Date()).filter(p=>p.type!=="literal").map(p=>[p.type,p.value]));
    const yest=new Date();yest.setDate(yest.getDate()-1);
    const yParts=Object.fromEntries(fmt.formatToParts(yest).filter(p=>p.type!=="literal").map(p=>[p.type,p.value]));
    const time=(parts.hour+":"+parts.minute).replace(/^0/,"");
    const dayKey=parts.year+"-"+parts.month+"-"+parts.day;
    if(dayKey===todayParts.year+"-"+todayParts.month+"-"+todayParts.day)return "aujourd’hui "+time;
    if(dayKey===yParts.year+"-"+yParts.month+"-"+yParts.day)return "hier "+time;
    return parts.day+"/"+parts.month+"/"+parts.year+" "+time;
  }catch{return formatLocal(iso)}
}
function statusLabel(status){
  return({done:"terminé",started:"en cours",failed:"échoué"}[status]||status||"");
}
function fillWhatIfScenarios(){
  const sel=$("whatIfScenario");if(!sel)return;
  const items=byKind("automation");
  const old=sel.value;
  sel.replaceChildren(...items.map(a=>{
    const o=document.createElement("option");o.value=a.id;o.textContent=a.data.name||"Scénario";return o;
  }));
  if(items.some(a=>a.id===old))sel.value=old;
}
$("whatIfRun")?.addEventListener("click",async()=>{
  const out=$("whatIfResult");if(!out)return;
  try{
    const id=$("whatIfScenario")?.value;
    const item=byKind("automation").find(a=>a.id===id);
    if(!item)throw Error("Choisissez un scénario.");
    const time=$("whatIfTime")?.value||"08:55";
    const profile=$("whatIfProfile")?.value||"weekday";
    const scenario=item.data;
    const trigger=scenario.trigger||(Array.isArray(scenario.triggers)?scenario.triggers[0]:null)||{kind:"clock.at",time,profile};
    const kind=trigger.kind||"clock.at";
    const payload=kind==="clock.at"?{time,profile}:{};
    const event={kind,payload,key:"whatif:"+Date.now(),at:new Date().toISOString()};
    out.textContent=JSON.stringify(await api("simulate","POST",{scenario,event}),null,2);
  }catch(e){out.textContent=e.message}
});
async function renderOpsPanels(){
  const runsBox=$("runsTimeline"),decBox=$("decisionsLog"),healthBox=$("healthDevices");
  fillWhatIfScenarios();
  if(runsBox){
    runsBox.replaceChildren();
    try{
      const runs=await api("runs");
      const names=Object.fromEntries(byKind("automation").map(a=>[a.id,a.data.name||"Scénario"]));
      (runs||[]).slice(0,40).forEach(run=>{
        const row=document.createElement("div");row.className="ops-row";
        row.innerHTML="<strong></strong><small></small>";
        const details=typeof run.details==="string"?run.details.replace(/^"|"$/g,""):"";
        row.querySelector("strong").textContent=formatRelative(run.startedAt)+" — "+(names[run.automationId]||"Scénario");
        row.querySelector("small").textContent=statusLabel(run.status)+(details?" · "+details:"");
        runsBox.append(row);
      });
      if(!runs?.length)runsBox.textContent="Aucune exécution récente.";
    }catch(e){runsBox.textContent=e.message}
  }
  if(decBox){
    decBox.replaceChildren();
    try{
      const rows=await api("decisions");
      (rows||[]).slice(0,40).forEach(d=>{
        const row=document.createElement("div");row.className="ops-row";
        row.innerHTML="<strong></strong><small></small>";
        row.querySelector("strong").textContent=formatRelative(d.at)+" — "+(d.outcome||"")+" · "+(d.subject||"");
        row.querySelector("small").textContent=d.reason||"";
        decBox.append(row);
      });
      if(!rows?.length)decBox.textContent="Pas encore de décisions enregistrées.";
    }catch(e){decBox.textContent=e.message}
  }
  if(healthBox){
    healthBox.replaceChildren();
    try{
      const health=await api("health/devices");
      const p=document.createElement("p");
      p.textContent=health.offlineCount?(health.offlineCount+" appareil(s) hors ligne sur "+health.total):("Tous les appareils joignables ("+health.total+")");
      healthBox.append(p);
      (health.offline||[]).forEach(d=>{
        const row=document.createElement("div");row.className="ops-row";
        row.innerHTML="<strong></strong><small></small>";
        row.querySelector("strong").textContent=d.name||d.id;
        row.querySelector("small").textContent="Hors ligne · maj "+formatRelative(d.updatedAt);
        healthBox.append(row);
      });
    }catch(e){healthBox.textContent=e.message}
  }
}
$("backupExport")?.addEventListener("click",async()=>{
  try{
    const data=await api("backup/config");
    const blob=new Blob([JSON.stringify(data,null,2)],{type:"application/json"});
    const a=document.createElement("a");a.href=URL.createObjectURL(blob);
    a.download="homedomotic-backup-"+new Date().toISOString().slice(0,10)+".json";a.click();
    $("backupStatus").textContent="Export téléchargé.";
  }catch(e){$("backupStatus").textContent=e.message}
});
$("backupRestore")?.addEventListener("click",async()=>{
  const file=$("backupFile")?.files?.[0];
  if(!file){$("backupStatus").textContent="Choisissez un fichier.";return}
  if(!confirm("Restaurer cette sauvegarde ? Les éléments listés seront réécrits."))return;
  try{
    const text=await file.text();
    const result=await api("backup/config","POST",JSON.parse(text));
    $("backupStatus").textContent=(result.restored||0)+" élément(s) restaurés.";
    await refresh(true);
  }catch(e){$("backupStatus").textContent=e.message}
});
function renderRooms(){
  const rooms=byKind("room"),assignments=byKind("assignment");
  updateImportButton();
  $("assign").disabled=!devices.length||!rooms.length;
  syncAssignmentFields();
  const roomBox=$("rooms");roomBox.replaceChildren();
  rooms.forEach(room=>{
    const line=entry(roomBox,room.data.name,"Supprimer",async()=>{
      if(selectedRoomId===room.id)selectedRoomId=null;
      await removeConfig(room.id);
    });
    const edit=document.createElement("button");
    edit.textContent=selectedRoomId===room.id?"Terminer le contour":"Modifier le contour";
    edit.className="room-edit";
    edit.onclick=()=>{selectedRoomId=selectedRoomId===room.id?null:room.id;renderRooms()};
    line.classList.toggle("selected-room",selectedRoomId===room.id);
    line.insertBefore(edit,line.querySelector("button"));
  });
  const assignmentBox=$("assignments");assignmentBox.replaceChildren();
  assignments.forEach(a=>{
    const room=rooms.find(r=>r.id===a.data.roomId);
    const device=devices.find(d=>d.id===a.data.deviceId);
    const text=(device?.name||a.data.deviceId)+" · "+(roleLabels[a.data.role]||a.data.role)+" · "+(room?.data.name||"Pièce inconnue")+(a.data.position?"":" · À placer");
    const line=entry(assignmentBox,text,"Retirer",()=>removeConfig(a.id));
    const move=document.createElement("button");move.textContent=a.data.position?"Déplacer":"Placer";
    move.className="room-edit";move.onclick=()=>startPlacement(a);
    line.insertBefore(move,line.querySelector("button"));
  });
  if(!assignments.length){const empty=document.createElement("p");empty.textContent="Aucun équipement affecté pour le moment.";assignmentBox.append(empty)}
  renderOpenings();
  renderPlan();
}
const compassDirections=[[0,"Nord"],[45,"Nord-est"],[90,"Est"],[135,"Sud-est"],[180,"Sud"],[225,"Sud-ouest"],[270,"Ouest"],[315,"Nord-ouest"]];
function renderOpenings(){
  const box=$("openings");box.replaceChildren();
  for(const room of byKind("room")){
    (room.data.openings||[]).forEach((opening,index)=>{
      const row=document.createElement("div");row.className="opening-row";
      const name=document.createElement("strong");name.textContent=(opening.kind==="door_window"?"Porte-fenêtre":"Fenêtre")+" · "+room.data.name;
      const select=document.createElement("select");select.setAttribute("aria-label","Orientation de la fenêtre de "+room.data.name);
      select.replaceChildren(...compassDirections.map(([degrees,label])=>{
        const option=document.createElement("option");option.value=String(degrees);option.textContent=label+" ("+degrees+"°)";return option;
      }));select.value=String(opening.azimuthDegrees);
      const save=document.createElement("button");save.type="button";save.textContent="Enregistrer";
      save.onclick=async()=>{
        save.disabled=true;
        const openings=room.data.openings.map((item,i)=>i===index?{...item,azimuthDegrees:Number(select.value)}:item);
        try{await saveConfig("room",{...room.data,openings},room.id);notice("Orientation de la fenêtre enregistrée.")}
        catch(error){notice(error.message,true);save.disabled=false}
      };
      row.append(name,select,save);box.append(row);
    });
  }
  if(!box.childElementCount){const empty=document.createElement("p");empty.textContent="Aucune orientation renseignée.";box.append(empty)}
}
function renderPlan(){
  const plan=$("plan");plan.replaceChildren();
  plan.classList.toggle("placing",placingDevice);
  const background=document.createElementNS(svgNS,"image");
  background.setAttribute("href","/apartment-trace.svg?v=7");
  background.setAttribute("x","0");background.setAttribute("y","0");
  background.setAttribute("width","100");background.setAttribute("height","80.2");
  background.setAttribute("preserveAspectRatio","none");
  plan.append(background);
  for(const room of byKind("room")){
    const points=room.data.polygon||[];
    if(points.length<3)continue;
    const polygon=document.createElementNS(svgNS,"polygon");
    polygon.setAttribute("points",points.map(p=>p.join(",")).join(" "));
    polygon.classList.toggle("selected",selectedRoomId===room.id);
    polygon.addEventListener("click",event=>{
      event.stopPropagation();
      if(placingDevice){placeDeviceAt(svgPoint(event));return}
      selectedRoomId=room.id;renderRooms();
    });
    plan.append(polygon);
    const cx=points.reduce((s,p)=>s+p[0],0)/points.length;
    const cy=points.reduce((s,p)=>s+p[1],0)/points.length;
    if(!planRoomTemplates.some(template=>template.name===room.data.name)){
      const label=document.createElementNS(svgNS,"text");label.setAttribute("x",cx);label.setAttribute("y",cy);label.textContent=room.data.name;plan.append(label);
    }
    if(selectedRoomId===room.id)points.forEach((p,index)=>{
      const circle=document.createElementNS(svgNS,"circle");circle.setAttribute("cx",p[0]);circle.setAttribute("cy",p[1]);circle.setAttribute("r",1.2);
      circle.addEventListener("pointerdown",event=>{event.preventDefault();drag={room,index,polygon,circle,points:points.map(x=>[...x])};circle.setPointerCapture(event.pointerId)});
      circle.addEventListener("pointermove",event=>{
        if(!drag||drag.circle!==circle)return;
        const point=svgPoint(event);drag.points[index]=point;circle.setAttribute("cx",point[0]);circle.setAttribute("cy",point[1]);
        polygon.setAttribute("points",drag.points.map(x=>x.join(",")).join(" "));
      });
      circle.addEventListener("pointerup",async event=>{
        if(!drag||drag.circle!==circle)return;event.stopPropagation();
        const updated={...room.data,polygon:drag.points};drag=null;
        try{await saveConfig("room",updated,room.id)}catch(error){notice(error.message,true)}
      });
      plan.append(circle);
    });
  }
  for(const assignment of byKind("assignment")){
    const point=assignment.data.position;
    if(!Array.isArray(point)||point.length!==2)continue;
    const pin=document.createElementNS(svgNS,"g");
    pin.classList.add("device-pin","role-"+(roleLabels[assignment.data.role]?assignment.data.role:"other"));
    pin.setAttribute("transform",`translate(${point[0]} ${point[1]})`);
    pin.setAttribute("role","button");pin.setAttribute("tabindex","0");
    const name=devices.find(d=>d.id===assignment.data.deviceId)?.name||assignment.data.deviceId;
    const label=`${name} · ${roleLabels[assignment.data.role]||assignment.data.role}`;
    pin.setAttribute("aria-label",label+". Cliquez pour déplacer.");
    const title=document.createElementNS(svgNS,"title");title.textContent=label;
    const dot=document.createElementNS(svgNS,"circle");dot.setAttribute("r","2.3");
    const symbol=document.createElementNS(svgNS,"text");symbol.setAttribute("text-anchor","middle");symbol.setAttribute("y",".65");symbol.textContent=roleSymbols[assignment.data.role]||"•";
    pin.append(title,dot,symbol);
    pin.addEventListener("click",event=>{event.stopPropagation();if(placingDevice)placeDeviceAt(svgPoint(event));else startPlacement(assignment)});
    pin.addEventListener("keydown",event=>{if(event.key==="Enter"||event.key===" "){event.preventDefault();startPlacement(assignment)}});
    plan.append(pin);
  }
  for(const room of byKind("room"))for(const opening of room.data.openings||[]){
    const [x,y]=opening.position;
    const marker=document.createElementNS(svgNS,"g");marker.classList.add("orientation-marker");
    marker.setAttribute("transform",`translate(${x-3.5} ${y})`);
    const title=document.createElementNS(svgNS,"title");
    const direction=compassDirections.find(([degrees])=>degrees===opening.azimuthDegrees)?.[1]||opening.azimuthDegrees+"°";
    title.textContent=`${opening.kind==="door_window"?"Porte-fenêtre":"Fenêtre"} de ${room.data.name} : ${direction}`;
    const arrow=document.createElementNS(svgNS,"path");arrow.setAttribute("d","M-1.4 0H1.4M.45-.9L1.4 0L.45.9");
    arrow.setAttribute("transform",`rotate(${opening.azimuthDegrees-90})`);
    const symbol=document.createElementNS(svgNS,"text");symbol.setAttribute("text-anchor","middle");symbol.setAttribute("y","-1.4");
    symbol.textContent=({0:"N",45:"NE",90:"E",135:"SE",180:"S",225:"SO",270:"O",315:"NO"})[opening.azimuthDegrees]||"•";
    marker.append(title,arrow,symbol);plan.append(marker);
  }
  if(draft.length){
    const poly=document.createElementNS(svgNS,"polyline");poly.setAttribute("points",draft.map(p=>p.join(",")).join(" "));
    poly.setAttribute("fill","none");poly.setAttribute("stroke","#ffd166");poly.setAttribute("stroke-width",".6");plan.append(poly);
    for(const p of draft){const c=document.createElementNS(svgNS,"circle");c.setAttribute("cx",p[0]);c.setAttribute("cy",p[1]);c.setAttribute("r",.9);plan.append(c)}
  }
}
const planRoomTemplates=[
  {name:"Salle de bains",polygon:[[19,6],[46,6],[46,25],[19,25]]},
  {name:"Chambre",polygon:[[48,6],[77,6],[77,39],[41,39],[41,27],[48,27]]},
  {name:"Entrée",polygon:[[19,27],[39,27],[39,39],[19,39]]},
  {name:"Séjour-cuisine",polygon:[[19,41],[65,41],[65,69],[19,69]]},
  {name:"Terrasse",polygon:[[67,41],[91,41],[91,69],[67,69]]}
];
function updateImportButton(){
  const missing=planRoomTemplates.filter(template=>!byKind("room").some(room=>room.data.name===template.name)).length;
  $("importPlanRooms").disabled=missing===0;
  $("importPlanRooms").textContent=missing?`Créer ${missing} pièce${missing>1?"s":""} du plan`:"Les 5 pièces sont prêtes";
}
$("importPlanRooms").onclick=async()=>{
  const button=$("importPlanRooms");button.disabled=true;
  try{
    const existing=new Set(byKind("room").map(room=>room.data.name));
    let created=0;
    for(const room of planRoomTemplates){
      if(existing.has(room.name))continue;
      await api("config","POST",{kind:"room",data:room});created++;
    }
    await refresh(true);
    notice(created?`${created} pièces ajoutées au plan.`:"Les cinq pièces du plan sont déjà présentes.");
  }catch(error){await refresh(true);notice(error.message,true)}
  finally{updateImportButton()}
};
function svgPoint(event){
  const p=$("plan").createSVGPoint();p.x=event.clientX;p.y=event.clientY;
  const result=p.matrixTransform($("plan").getScreenCTM().inverse());
  const bounds=$("plan").viewBox.baseVal;
  return [Math.round(Math.max(bounds.x,Math.min(bounds.x+bounds.width,result.x))*10)/10,
    Math.round(Math.max(bounds.y,Math.min(bounds.y+bounds.height,result.y))*10)/10];
}
function pointInPolygon(point,polygon){
  if(!Array.isArray(polygon))return false;
  const [x,y]=point;let inside=false;
  for(let i=0,j=polygon.length-1;i<polygon.length;j=i++){
    const [xi,yi]=polygon[i],[xj,yj]=polygon[j];
    if((yi>y)!==(yj>y)&&x<(xj-xi)*(y-yi)/(yj-yi)+xi)inside=!inside;
  }
  return inside;
}
function stopPlacement(){
  placingDevice=false;placingAssignmentId=null;
  $("assignDevice").disabled=false;
  $("assign").textContent="Choisir l’emplacement";
  $("cancelPlacement").hidden=true;
  $("placementHint").textContent="";
  $("plan").classList.remove("placing");
}
function startPlacement(assignment=null){
  if(assignment){
    $("assignDevice").value=assignment.data.deviceId;
    $("assignRole").value=assignment.data.role;
    $("assignRoom").value=assignment.data.roomId;
  }
  if(!$("assignDevice").value||!$("assignRoom").value){
    $("placementHint").textContent="Associez d’abord un appareil et créez les pièces du plan.";return;
  }
  placingDevice=true;placingAssignmentId=assignment?.id||byKind("assignment").find(a=>a.data.deviceId===$("assignDevice").value)?.id||null;
  draft=[];renderPlan();
  $("assignDevice").disabled=true;
  $("assign").textContent="Cliquez sur le plan";
  $("cancelPlacement").hidden=false;
  $("placementHint").textContent="Cliquez sur le plan à l’emplacement de l’équipement. Sa pièce sera reconnue automatiquement.";
}
async function placeDeviceAt(point){
  if(!placingDevice||placingBusy)return;
  const deviceId=$("assignDevice").value;
  const room=byKind("room").find(r=>pointInPolygon(point,r.data.polygon))||byKind("room").find(r=>r.id===$("assignRoom").value);
  if(!deviceId||!room){$("placementHint").textContent="Choisissez un appareil et une pièce.";return}
  const previous=byKind("assignment").find(a=>a.data.deviceId===deviceId);
  const id=previous?.id===placingAssignmentId?placingAssignmentId:previous?.id;
  placingBusy=true;
  try{
    await saveConfig("assignment",{...previous?.data,deviceId,roomId:room.id,role:$("assignRole").value,position:point},id);
    $("assignRoom").value=room.id;
    stopPlacement();notice("Équipement placé dans « "+room.data.name+" ».");
  }catch(error){$("placementHint").textContent=error.message;notice(error.message,true)}
  finally{placingBusy=false}
}
$("plan").addEventListener("click",event=>{
  if(drag||event.target.tagName==="circle")return;
  if(placingDevice){placeDeviceAt(svgPoint(event));return}
  if(!$("newRoomPanel").open)return;
  draft.push(svgPoint(event));renderPlan();
});
$("cancelPlacement").onclick=stopPlacement;
$("finishRoom").onclick=async()=>{try{if(draft.length<3)throw Error("Placez au moins trois points.");await saveConfig("room",{name:$("roomName").value,polygon:draft});draft=[];$("roomName").value="";renderPlan();notice("Pièce enregistrée.")}catch(e){notice(e.message,true)}};
$("cancelRoom").onclick=()=>{draft=[];renderPlan()};
$("assign").onclick=()=>{if(!placingDevice)startPlacement()};
function renderNetwork(discovered,facts){
  $("discovered").replaceChildren();
  discovered.forEach(d=>{
    const row=entry($("discovered"),d.ip+" · "+d.mac,"Choisir",()=>{
      $("networkIp").value=d.ip;$("networkMac").value=d.mac;
    });row.classList.add("muted");
  });
  $("networkItems").replaceChildren();
  byKind("network_device").forEach(item=>{
    const line=entry($("networkItems"),item.data.name+" · "+item.data.ip+" · "+item.data.absenceMinutes+" min","Retirer",()=>removeConfig(item.id));
    const status=document.createElement("small");status.textContent=" · "+(facts["network:"+item.id]?.status||"inconnu");line.prepend(status);
  });
  if(!byKind("network_device").length)$("networkItems").textContent="Aucun appareil réseau suivi pour la présence.";
}
$("trackNetwork").onclick=async()=>{try{
  await saveConfig("network_device",{name:$("networkName").value,ip:$("networkIp").value,mac:$("networkMac").value.toLowerCase(),absenceMinutes:Number($("networkDelay").value)});
  notice("Appareil réseau suivi.");
}catch(e){notice(e.message,true)}};
function settingsPayload(extra={}){
  const current=byKind("settings")[0]?.data||{};
  return {...current,...extra};
}
function renderSettings(weather,sun,updateForms){
  const settings=byKind("settings")[0];
  if(updateForms&&settings&&!(["latitude","longitude","timeZone"].includes(document.activeElement?.id))){
    $("latitude").value=settings.data.latitude??"";$("longitude").value=settings.data.longitude??"";$("timeZone").value=settings.data.timeZone||"Europe/Berlin";
  }
  if(updateForms&&!settings)$("timeZone").value=Intl.DateTimeFormat().resolvedOptions().timeZone||"Europe/Berlin";
  const details=[];
  if(weather?.temperature_2m!==undefined)details.push(`Température extérieure : ${weather.temperature_2m} °C`);
  if(weather?.relative_humidity_2m!==undefined)details.push(`Humidité extérieure : ${weather.relative_humidity_2m} %`);
  for(const [key,label] of [["sunrise","Lever du soleil"],["sunset","Coucher du soleil"]])
    if(sun?.[key])details.push(`${label} : ${new Date(sun[key]).toLocaleTimeString("fr-FR",{hour:"2-digit",minute:"2-digit"})}`);
  $("weather").textContent=details.length?details.join(" · "):"La météo et les horaires du soleil apparaîtront après l’enregistrement de la position.";
  if(updateForms){
    const mode=byKind("mode")[0];if(mode&&document.activeElement!==$("mode"))$("mode").value=mode.data.value;
    $("exceptions").replaceChildren();
    byKind("schedule_exception").forEach(item=>entry($("exceptions"),item.data.date+" · "+item.data.profile,"Supprimer",()=>removeConfig(item.id)));
  }
}
async function saveLocation(){
  const latText=$("latitude").value.trim(),lonText=$("longitude").value.trim();
  if(!latText||!lonText)throw Error("Renseignez la latitude et la longitude.");
  const latitude=Number(latText),longitude=Number(lonText),timeZone=$("timeZone").value.trim();
  if(!Number.isFinite(latitude)||latitude < -90||latitude > 90||
     !Number.isFinite(longitude)||longitude < -180||longitude > 180)throw Error("Coordonnées invalides.");
  if(!timeZone)throw Error("Renseignez un fuseau horaire.");
  await saveConfig("settings",settingsPayload({latitude,longitude,timeZone}),byKind("settings")[0]?.id);
  $("locationStatus").textContent="Position enregistrée pour la météo et le soleil.";
}
$("saveSettings").onclick=async()=>{try{await saveLocation()}catch(e){$("locationStatus").textContent=e.message;notice(e.message,true)}};
$("useLocation").onclick=()=>{
  const status=$("locationStatus"),button=$("useLocation");
  if(!window.isSecureContext||!navigator.geolocation){
    status.textContent="La position nécessite une connexion sécurisée (HTTPS ou localhost). Vous pouvez la saisir ci-dessous.";
    document.querySelector(".manual-location").open=true;return;
  }
  button.disabled=true;status.textContent="Recherche de votre position…";
  navigator.geolocation.getCurrentPosition(async position=>{
    $("latitude").value=position.coords.latitude.toFixed(5);
    $("longitude").value=position.coords.longitude.toFixed(5);
    $("timeZone").value=Intl.DateTimeFormat().resolvedOptions().timeZone||$("timeZone").value;
    try{await saveLocation()}catch(e){status.textContent=e.message;document.querySelector(".manual-location").open=true}
    finally{button.disabled=false}
  },error=>{
    const reasons={1:"Autorisation refusée.",2:"Position indisponible sur cet appareil.",3:"Recherche de position trop longue."};
    status.textContent=(reasons[error.code]||"Impossible d’obtenir la position.")+" Vous pouvez la saisir ci-dessous.";
    document.querySelector(".manual-location").open=true;button.disabled=false;
  },{enableHighAccuracy:false,timeout:12000,maximumAge:300000});
};
$("saveMode").onclick=async()=>{try{
  await saveConfig("mode",{value:$("mode").value,source:$("mode").value==="away"?"manual":"auto"},byKind("mode")[0]?.id);notice("Mode enregistré.");
}catch(e){notice(e.message,true)}};
$("saveException").onclick=async()=>{try{
  const date=$("exceptionDate").value;
  await saveConfig("schedule_exception",{date,profile:$("exceptionProfile").value},byKind("schedule_exception").find(x=>x.data.date===date)?.id);
  notice("Exception enregistrée.");
}catch(e){notice(e.message,true)}};
function renderPresets(){
  options($("preset"),presets,"id","title");
  const preset=presets.find(p=>p.id===$("preset").value);
  $("presetDescription").textContent=preset?.description||"";
  const form=$("presetParameters");form.replaceChildren();
  if(!preset)return;
  for(const field of preset.parameters){
    const label=document.createElement("label");label.textContent=field.label;form.append(label);
    let input;
    if(field.type==="device"||field.type==="room"||field.type==="network"||field.type==="profile"){
      input=document.createElement("select");
      const items=field.type==="device"?devices.map(d=>({id:d.id,name:d.name})):
        field.type==="profile"?[{id:"weekday",name:"Semaine"},{id:"weekend",name:"Week-end"},{id:"all",name:"Tous les jours"}]:
        byKind(field.type==="room"?"room":"network_device").map(d=>({id:d.id,name:d.data.name}));
      options(input,items);
    }else{input=document.createElement("input");input.value=field.default??"";input.type=field.type==="number"?"number":field.type==="time"?"time":"text"}
    input.dataset.parameter=field.name;form.append(input);
  }
}
$("preset").onchange=renderPresets;
function instantiate(template,values){
  if(Array.isArray(template))return template.map(x=>instantiate(x,values));
  if(template&&typeof template==="object")return Object.fromEntries(Object.entries(template).map(([k,v])=>[k,instantiate(v,values)]));
  if(typeof template==="string"&&/^{{[a-zA-Z0-9_]+}}$/.test(template))return values[template.slice(2,-2)];
  return template;
}
$("usePreset").onclick=()=>{
  pendingSuggestion=null;
  const preset=presets.find(p=>p.id===$("preset").value);if(!preset)return;
  const values={};for(const field of preset.parameters){
    const input=$("presetParameters").querySelector('[data-parameter="'+field.name+'"]');
    values[field.name]=field.type==="number"?Number(input.value):input.value;
  }
  selectedScenario=null;loadScenario(instantiate(preset.template,values),null);notice("Modèle prêt : vérifiez les paramètres et enregistrez.");
};
function emptyScenario(){
  return {schemaVersion:1,name:"Nouveau scénario",enabled:false,
    trigger:{kind:"device.changed",deviceId:devices[0]?.id||"",property:"occupancy",operator:"eq",value:true},
    conditions:{all:[]},actions:[{kind:"device.set",deviceId:devices[0]?.id||"",property:"state",value:"ON"}]};
}
function updateGuideFields(){
  const trigger=$("guideTrigger").value,action=$("guideAction").value;
  $("guideTriggerDevice").hidden=trigger!=="device.changed";
  $("guideTriggerClock").hidden=trigger!=="clock.at";
  $("guideTriggerSun").hidden=trigger!=="sunrise"&&trigger!=="sunset";
  $("guideConditionDevice").hidden=$("guideCondition").value!=="device.value";
  $("guideActionDevice").hidden=action!=="device.set";
  $("guideActionRoom").hidden=action!=="room.lights";
  const waitOn=$("guideWaitEnabled").checked;
  $("guideWaitFields").hidden=!waitOn;
  const waitKind=$("guideWaitKind").value;
  $("guideWaitDevice").hidden=!waitOn||(waitKind!=="device.changed"&&waitKind!=="light.turned_on"&&waitKind!=="return.motion");
  $("guideWaitNetwork").hidden=!waitOn||(waitKind!=="network.enter"&&waitKind!=="network.leave");
  const detailIds=["guideWaitProperty","guideWaitOperator","guideWaitValue"];
  for(const id of detailIds){
    const el=$(id);if(!el)continue;
    const row=el.previousElementSibling;
    const hide=waitKind==="light.turned_on"||waitKind==="return.motion";
    el.hidden=hide;if(row?.tagName==="LABEL")row.hidden=hide;
  }
  document.querySelector(".condition-node").classList.toggle("is-optional",$("guideCondition").value!=="device.value");
}
for(const id of ["guideTrigger","guideCondition","guideAction","guideWaitEnabled","guideWaitKind"])$(id).onchange=updateGuideFields;
function guideJson(id){try{return JSON.parse($(id).value)}catch{throw Error("Valeur JSON invalide : "+$(id).previousElementSibling?.textContent)}}
function guideWaitAction(){
  const awaitKind=$("guideWaitKind").value;
  const timeoutMinutes=Number($("guideWaitTimeout").value);
  if(!Number.isFinite(timeoutMinutes)||timeoutMinutes<1||timeoutMinutes>1440)throw Error("Délai d’attente invalide (1 à 1440 minutes).");
  const onTimeout=$("guideWaitOnTimeout").value;
  if(awaitKind==="device.changed"){
    if(!$("guideWaitDeviceId").value||!$("guideWaitProperty").value.trim())throw Error("Complétez l’événement d’attente.");
    return{kind:"wait.event",awaitKind,deviceId:$("guideWaitDeviceId").value,property:$("guideWaitProperty").value.trim(),
      operator:$("guideWaitOperator").value,value:guideJson("guideWaitValue"),timeoutMinutes,onTimeout};
  }
  if(awaitKind==="light.turned_on"||awaitKind==="return.motion"){
    if(!$("guideWaitDeviceId").value)throw Error(awaitKind==="return.motion"?"Choisissez le capteur de passage.":"Choisissez la lumière à attendre.");
    return{kind:"wait.event",awaitKind,deviceId:$("guideWaitDeviceId").value,timeoutMinutes,onTimeout};
  }
  if(!$("guideWaitNetworkId").value)throw Error("Choisissez l’appareil réseau à attendre.");
  return{kind:"wait.event",awaitKind,networkDeviceId:$("guideWaitNetworkId").value,timeoutMinutes,onTimeout};
}
function guideScenario(){
  const name=$("guideName").value.trim();if(!name)throw Error("Donnez un nom au scénario.");
  const kind=$("guideTrigger").value;let trigger;
  if(kind==="device.changed"){
    if(!$("guideDevice").value||!$("guideProperty").value.trim())throw Error("Choisissez un appareil et une propriété déclencheuse.");
    trigger={kind,deviceId:$("guideDevice").value,property:$("guideProperty").value.trim(),operator:"eq",value:guideJson("guideValue")};
  }else if(kind==="clock.at")trigger={kind,time:$("guideTime").value,profile:$("guideProfile").value};
  else trigger={kind,offsetMinutes:Number($("guideOffset").value)};
  let conditions={all:[]};
  if($("guideCondition").value==="device.value"){
    if(!$("guideConditionDeviceId").value||!$("guideConditionProperty").value.trim())throw Error("Complétez la condition de mesure.");
    conditions={all:[{kind:"device.value",deviceId:$("guideConditionDeviceId").value,
      property:$("guideConditionProperty").value.trim(),operator:$("guideConditionOperator").value,value:guideJson("guideConditionValue")}]};
  }
  const actionKind=$("guideAction").value;let action;
  if(actionKind==="device.set"){
    if(!$("guideActionDeviceId").value||!$("guideActionProperty").value.trim())throw Error("Complétez l’action sur l’appareil.");
    action={kind:actionKind,deviceId:$("guideActionDeviceId").value,property:$("guideActionProperty").value.trim(),value:guideJson("guideActionValue")};
  }else if(actionKind==="room.lights"){
    if(!$("guideActionRoomId").value)throw Error("Choisissez la pièce à éclairer.");
    action={kind:actionKind,roomId:$("guideActionRoomId").value,state:$("guideActionState").value};
  }else action={kind:actionKind};
  const actions=$("guideWaitEnabled").checked?[guideWaitAction(),action]:[action];
  return {schemaVersion:1,name,enabled:$("guideEnabled").checked,trigger,conditions,actions};
}
function guideCompatible(data){
  const t=data?.trigger,c=data?.conditions,a=data?.actions;
  const keys=(value,allowed)=>value&&Object.keys(value).every(key=>allowed.includes(key));
  const triggerKeys={"device.changed":["kind","deviceId","property","operator","value"],"clock.at":["kind","time","profile"],sunrise:["kind","offsetMinutes"],sunset:["kind","offsetMinutes"]};
  const actionKeys={"device.set":["kind","deviceId","property","value"],"room.lights":["kind","roomId","state"],"home.lights.off":["kind"]};
  const waitKeysDevice=["kind","awaitKind","deviceId","property","operator","value","timeoutMinutes","onTimeout"];
  const waitKeysLight=["kind","awaitKind","deviceId","timeoutMinutes","onTimeout"];
  const waitKeysMotion=["kind","awaitKind","deviceId","timeoutMinutes","onTimeout"];
  const waitKeysNet=["kind","awaitKind","networkDeviceId","timeoutMinutes","onTimeout"];
  const final=a?.[a.length-1];
  const wait=a?.length===2?a[0]:null;
  const waitOk=!wait||(wait.kind==="wait.event"&&(
    (wait.awaitKind==="device.changed"&&keys(wait,waitKeysDevice))||
    (wait.awaitKind==="light.turned_on"&&keys(wait,waitKeysLight))||
    (wait.awaitKind==="return.motion"&&keys(wait,waitKeysMotion))||
    ((wait.awaitKind==="network.enter"||wait.awaitKind==="network.leave")&&keys(wait,waitKeysNet))));
  return data?.schemaVersion===1&&keys(data,["schemaVersion","name","enabled","trigger","conditions","actions"])&&
    ["device.changed","clock.at","sunrise","sunset"].includes(t?.kind)&&
    (t.kind!=="device.changed"||t.operator==="eq")&&
    keys(t,triggerKeys[t.kind])&&keys(c,["all"])&&
    Array.isArray(c?.all)&&c.all.length<=1&&(!c.all.length||c.all[0].kind==="device.value"&&
      ["lt","lte","gt","gte","eq"].includes(c.all[0].operator)&&keys(c.all[0],["kind","deviceId","property","operator","value"]))&&
    Array.isArray(a)&&a.length>=1&&a.length<=2&&waitOk&&
    final&&["device.set","room.lights","home.lights.off"].includes(final.kind)&&keys(final,actionKeys[final.kind]);
}
function loadScenario(data,id){
  selectedScenario=id;$("scenarioJson").value=JSON.stringify(data,null,2);$("guideError").textContent="";$("guideSimulation").textContent="";
  if(!guideCompatible(data)){$("guideSave").disabled=true;$("guideSimulate").disabled=true;
    $("guideError").textContent="Cette règle contient des options avancées. Modifiez-la dans le JSON pour conserver tous ses paramètres.";
    $("advancedScenario").open=true;$("guidedEditor").open=false;$("advancedScenario").scrollIntoView({behavior:"smooth"});return}
  $("guideSave").disabled=false;$("guideSimulate").disabled=false;
  $("advancedScenario").open=false;$("guidedEditor").open=true;$("guideName").value=data.name;$("guideEnabled").checked=data.enabled;
  const t=data.trigger;$("guideTrigger").value=t.kind;
  if(t.kind==="device.changed"){$("guideDevice").value=t.deviceId;$("guideProperty").value=t.property;$("guideValue").value=JSON.stringify(t.value)}
  if(t.kind==="clock.at"){$("guideTime").value=t.time;$("guideProfile").value=t.profile}
  if(t.kind==="sunrise"||t.kind==="sunset")$("guideOffset").value=t.offsetMinutes||0;
  const c=data.conditions.all[0];$("guideCondition").value=c?"device.value":"none";
  if(c){$("guideConditionDeviceId").value=c.deviceId;$("guideConditionProperty").value=c.property;$("guideConditionOperator").value=c.operator;$("guideConditionValue").value=JSON.stringify(c.value)}
  const wait=data.actions[0]?.kind==="wait.event"?data.actions[0]:null;
  const a=wait?data.actions[1]:data.actions[0];
  $("guideWaitEnabled").checked=!!wait;
  if(wait){
    $("guideWaitKind").value=wait.awaitKind;
    $("guideWaitTimeout").value=wait.timeoutMinutes||120;
    $("guideWaitOnTimeout").value=wait.onTimeout||"abort";
    if(wait.deviceId)$("guideWaitDeviceId").value=wait.deviceId;
    if(wait.property)$("guideWaitProperty").value=wait.property;
    if(wait.operator)$("guideWaitOperator").value=wait.operator;
    if(wait.value!==undefined)$("guideWaitValue").value=JSON.stringify(wait.value);
    if(wait.networkDeviceId)$("guideWaitNetworkId").value=wait.networkDeviceId;
  }
  $("guideAction").value=a.kind;
  if(a.kind==="device.set"){$("guideActionDeviceId").value=a.deviceId;$("guideActionProperty").value=a.property;$("guideActionValue").value=JSON.stringify(a.value)}
  if(a.kind==="room.lights"){$("guideActionRoomId").value=a.roomId;$("guideActionState").value=a.state}
  updateGuideFields();$("guideName").scrollIntoView({behavior:"smooth"});
}
$("guideSave").onclick=async()=>{try{
  const data=guideScenario();$("guideError").textContent="";
  const saved=await saveConfig("automation",data,selectedScenario);selectedScenario=saved.id;
  $("scenarioJson").value=JSON.stringify(data,null,2);
  if(pendingSuggestion){await decideLearning(pendingSuggestion,"accepted");pendingSuggestion=null}
  notice("Scénario enregistré.");
}catch(e){$("guideError").textContent=e.message}};
$("guideSimulate").onclick=async()=>{try{
  const data=guideScenario();$("guideError").textContent="";
  $("guideSimulation").textContent=JSON.stringify(await simulateData(data),null,2);
}catch(e){$("guideError").textContent=e.message}};
$("newScenario").onclick=()=>{pendingSuggestion=null;loadScenario(emptyScenario(),null)};
$("newGuidedScenario").onclick=()=>{pendingSuggestion=null;loadScenario(emptyScenario(),null)};
updateGuideFields();
async function decideLearning(s,status){
  await api("config/"+s.decisionId,"PUT",{kind:"learning_decision",data:{key:s.id,status,
    ...(status==="accepted"?{automationId:s.automationId}:{})}});
  await refresh(true);
}
function renderLearning(suggestions){
  const box=$("learningSuggestions");box.replaceChildren();
  const decided=new Set(byKind("learning_decision").map(x=>x.data.key));
  const pending=suggestions.filter(s=>!decided.has(s.id));
  if(!pending.length){box.textContent="Aucune suggestion pour le moment.";return}
  pending.forEach(s=>{
    const line=document.createElement("div");line.className="card";
    const title=document.createElement("strong");title.textContent=s.title;
    const info=document.createElement("p");info.textContent=`${s.distinctDays} jours · ${s.occurrences} observations · vers ${s.suggestedTime} · confiance ${s.confidence}`;
    const warning=document.createElement("p");warning.textContent=s.warning;
    const preview=document.createElement("pre");preview.textContent=JSON.stringify(s.scenario,null,2);preview.hidden=true;
    const examine=document.createElement("button");examine.textContent="Examiner";examine.onclick=()=>{preview.hidden=!preview.hidden};
    const edit=document.createElement("button");edit.textContent="Modifier puis enregistrer";
    edit.onclick=()=>{pendingSuggestion=s;loadScenario(s.scenario,s.automationId)};
    const accept=document.createElement("button");accept.textContent="Créer actif";
    accept.onclick=async()=>{if(!confirm(s.warning+"\n\nCréer ce scénario actif ?"))return;
      try{await api("config/"+s.automationId,"PUT",{kind:"automation",data:s.scenario});await decideLearning(s,"accepted");notice("Scénario actif créé.")}
      catch(e){notice(e.message,true)}};
    const reject=document.createElement("button");reject.textContent="Rejeter";
    reject.onclick=async()=>{try{await decideLearning(s,"rejected")}catch(e){notice(e.message,true)}};
    line.append(title,info,warning,examine,edit,accept,reject,preview);box.append(line);
  });
}
function requestUuid(){
  try{if(typeof crypto!=="undefined"&&typeof crypto.randomUUID==="function")return crypto.randomUUID()}catch(_){}
  try{
    if(typeof crypto!=="undefined"&&typeof crypto.getRandomValues==="function"){
      const bytes=crypto.getRandomValues(new Uint8Array(16));
      bytes[6]=(bytes[6]&15)|64;bytes[8]=(bytes[8]&63)|128;
      const hex=Array.from(bytes,b=>b.toString(16).padStart(2,"0")).join("");
      return [hex.slice(0,8),hex.slice(8,12),hex.slice(12,16),hex.slice(16,20),hex.slice(20)].join("-");
    }
  }catch(_){}
  const bytes=new Uint8Array(16);
  for(let i=0;i<16;i++)bytes[i]=Math.floor(Math.random()*256);
  bytes[6]=(bytes[6]&15)|64;bytes[8]=(bytes[8]&63)|128;
  const hex=Array.from(bytes,b=>b.toString(16).padStart(2,"0")).join("");
  return [hex.slice(0,8),hex.slice(8,12),hex.slice(12,16),hex.slice(16,20),hex.slice(20)].join("-");
}
const manualRequests=new Map();
function friendlyDevice(id){
  if(!id)return "un appareil";
  return devices.find(d=>d.id===id)?.name||"un appareil";
}
function friendlyRoom(id){
  if(!id)return "une pièce";
  return byKind("room").find(r=>r.id===id)?.data?.name||"une pièce";
}
function friendlyNetwork(id){
  if(!id)return "un appareil réseau";
  return byKind("network_device").find(n=>n.id===id)?.data?.name||"un appareil réseau";
}
function friendlySession(id){
  if(!id)return "une séance";
  return byKind("session").find(s=>s.id===id)?.data?.name||"une séance";
}
function humanValue(value){
  if(value===true)return "oui";
  if(value===false)return "non";
  if(value==="ON")return "allumé";
  if(value==="OFF")return "éteint";
  if(value==="OPEN")return "ouvert";
  if(value==="CLOSE")return "fermé";
  if(typeof value==="number")return String(value);
  if(typeof value==="string"&&value.length<=24&&!/^[0-9a-f-]{20,}$/i.test(value))return value;
  return null;
}
function scenarioTriggers(data){
  if(Array.isArray(data?.triggers)&&data.triggers.length)return data.triggers;
  return data?.trigger?[data.trigger]:[];
}
function scenarioSummary(data){
  const actions=Array.isArray(data?.actions)?data.actions.length:0;
  const triggers=scenarioTriggers(data).length;
  const parts=[actions+" action"+(actions>1?"s":"")];
  if(triggers)parts.push(triggers+" déclencheur"+(triggers>1?"s":""));
  return parts.join(", ");
}
function triggerStep(trigger){
  const meta=triggerMeta[trigger?.kind]||{label:"Déclencheur",icon:"device"};
  let detail="";
  switch(trigger?.kind){
    case "device.changed":
      detail=friendlyDevice(trigger.deviceId);
      if(trigger.property==="occupancy"||trigger.property==="presence")detail+=(trigger.value===true?" · présence":trigger.value===false?" · absence":"");
      else if(trigger.property){const v=humanValue(trigger.value);detail+=" · "+trigger.property+(v?" = "+v:"");}
      break;
    case "clock.at":
      detail=(trigger.time||"")+(trigger.profile==="weekday"?" · semaine":trigger.profile==="weekend"?" · week-end":"");
      break;
    case "sunrise": case "sunset":
      detail=(trigger.offsetMinutes?("+"+trigger.offsetMinutes+" min"):"à l’heure");
      break;
    case "network.enter": case "network.leave": case "network.quiet_departure":
      detail=friendlyNetwork(trigger.networkDeviceId);break;
    case "light.turned_on": detail=friendlyDevice(trigger.deviceId);break;
    case "sensor.lux": detail="Luminosité · "+friendlyDevice(trigger.deviceId);break;
    case "return.motion": detail="Passage · "+friendlyDevice(trigger.deviceId);break;
    case "solar.check": detail="Vérification solaire";break;
    case "manual.only": detail="Lancement manuel";break;
    default: detail=meta.label;
  }
  return{icon:meta.icon,title:meta.label,detail};
}
function actionStep(action){
  const kind=action?.kind||"";
  const device=()=>friendlyDevice(action.deviceId);
  const room=()=>friendlyRoom(action.roomId);
  const net=()=>friendlyNetwork(action.networkDeviceId);
  switch(kind){
    case "device.set":{
      if(action.property==="state"&&action.value==="ON")return{icon:"bulb",title:"Allumer",detail:device()};
      if(action.property==="state"&&action.value==="OFF")return{icon:"bulb",title:"Éteindre",detail:device()};
      if(action.property==="state"&&action.value==="OPEN")return{icon:"cover",title:"Ouvrir",detail:device()};
      if(action.property==="state"&&action.value==="CLOSE")return{icon:"cover",title:"Fermer",detail:device()};
      const v=humanValue(action.value);
      return{icon:"device",title:"Régler "+(action.property||"appareil"),detail:device()+(v?" · "+v:"")};
    }
    case "room.lights": return{icon:"bulb",title:action.state==="OFF"?"Éteindre la pièce":"Allumer la pièce",detail:room()};
    case "room.shutters": return{icon:"cover",title:action.state==="CLOSE"?"Fermer les volets":"Ouvrir les volets",detail:room()};
    case "home.lights.off": return{icon:"bulb",title:"Éteindre la maison",detail:"Toutes les lumières"};
    case "home.alert": return{icon:"hand",title:"Alerte foyer",detail:typeof action.value==="string"?action.value:"Notification"};
    case "home.lights_off_except_room": return{icon:"bulb",title:"Éteindre sauf une pièce",detail:room()};
    case "room.lights_off_elsewhere": return{icon:"bulb",title:"Éteindre les autres pièces",detail:"Sauf "+room()};
    case "room.lights_off_for_sensor": return{icon:"bulb",title:"Éteindre si la pièce est vide",detail:friendlyDevice(action.deviceId)};
    case "wait.delay": return{icon:"clock",title:"Petite pause",detail:(action.seconds||action.minutes||3)+" s"};
    case "light.wake": return{icon:"sun",title:"Réveil lumineux",detail:device()+(action.minutes?" · "+action.minutes+" min":"")};
    case "light.ramp": return{icon:"lux",title:"Rampe lumineuse",detail:device()+(action.minutes?" · "+action.minutes+" min":"")};
    case "light.start_level": return{icon:"bulb",title:"Allumer doucement",detail:device()};
    case "light.default_white": return{icon:"sun",title:"Blanc solaire",detail:device()};
    case "light.fade_off": return{icon:"bulb",title:"Extinction progressive",detail:device()+(action.minutes?" · "+action.minutes+" min":"")};
    case "wait.event":{
      const wait=triggerStep({kind:action.awaitKind,deviceId:action.deviceId,property:action.property,value:action.value,networkDeviceId:action.networkDeviceId});
      const timeout=action.timeoutMinutes?" · max "+action.timeoutMinutes+" min":"";
      const abort=action.onTimeout==="continue"?" · sinon continuer":" · sinon arrêter";
      return{icon:"clock",title:"Attendre · "+wait.title,detail:wait.detail+timeout+abort};
    }
    case "return.arm": return{icon:"arrive",title:"Mémoriser l’arrivée",detail:"Parcours retour · "+net()};
    case "return.consume": return{icon:"motion",title:"Enregistrer le passage",detail:"Suite du parcours retour"};
    case "return.finish": return{icon:"hand",title:"Clôturer le parcours",detail:"Après arrivée du PC"};
    case "return.cancel": return{icon:"leave",title:"Annuler le parcours retour",detail:net()};
    case "cover.open_on_return": return{icon:"cover",title:"Ouvrir si retour en cours",detail:device()};
    case "cover.open_for_sun": return{icon:"sun",title:"Ouvrir pour le jour",detail:device()};
    case "cover.close_unless_closed": return{icon:"cover",title:"Fermer si encore ouvert",detail:device()};
    case "session.set": return{icon:"hand",title:action.value===false?"Fin de séance":"Début de séance",detail:friendlySession(action.sessionId)};
    case "mode.set": return{icon:"clock",title:"Changer de mode",detail:action.value||""};
    case "room.regulate_lux": return{icon:"lux",title:"Réguler la luminosité",detail:room()};
    case "home.end_return": return{icon:"leave",title:"Clore le parcours retour",detail:net()};
    default:{
      const meta=actionMeta[kind];
      return{icon:meta?.icon||"device",title:meta?.label||"Action",detail:kind.includes(".")?kind.split(".").pop():"étape"};
    }
  }
}
function appendScenarioStep(flow,step,eyebrow){
  const row=document.createElement("div");row.className="scenario-step";
  const icon=document.createElement("div");icon.className="scenario-step-icon";
  icon.append(vectorIcon(step.icon,"scenario-badge-icon"));
  const text=document.createElement("div");
  if(eyebrow){const small=document.createElement("small");small.textContent=eyebrow;text.append(small)}
  const title=document.createElement("strong");title.textContent=step.title;
  text.append(title);
  if(step.detail){const detail=document.createElement("small");detail.textContent=step.detail;text.append(detail)}
  row.append(icon,text);flow.append(row);
}
async function runScenarioManual(item){
  if(!confirm("Lancer « "+item.data.name+" » maintenant ? Les appareils concernés recevront les commandes."))return;
  const version=item.id+"/"+item.editedAt;
  const requestId=manualRequests.get(version)??requestUuid();
  manualRequests.set(version,requestId);
  try{
    const result=await api("automations/"+item.id+"/run","POST",{requestId,expectedEditedAt:item.editedAt});
    manualRequests.delete(version);
    notice(result.status==="already_started"?"Cette demande a déjà été prise en compte."
      :result.status==="aborted"?"Scénario interrompu : conditions non réunies."
      :result.status==="waiting"?"Scénario en attente d’un événement."
      :"Commandes du scénario publiées.");
  }catch(error){notice(error.message,true)}
}
function openScenarioDialog(item){
  const dialog=$("scenarioDialog");
  const body=$("scenarioDialogBody");
  if(!dialog||!body){notice("Fenêtre scénario indisponible. Rechargez la page (Ctrl+F5).",true);return}
  try{
    body.replaceChildren();
    const data=item.data||{};
    const head=document.createElement("div");head.className="device-dialog-head";
    const accent=document.createElement("div");accent.className="device-accent dialog-accent";
    const meta=triggerMeta[data.trigger?.kind]||{label:"Scénario",icon:"device"};
    accent.style.background="#ae354b";accent.append(vectorIcon(meta.icon,"accent-glyph"));
    const titles=document.createElement("div");
    const title=document.createElement("h3");title.textContent=data.name||"Scénario";
    const status=document.createElement("p");status.textContent=data.enabled?"Actif":"Désactivé";
    titles.append(title,status);head.append(accent,titles);
    const flow=document.createElement("div");flow.className="scenario-flow";
    const triggers=scenarioTriggers(data);
    triggers.forEach((trigger,index)=>appendScenarioStep(flow,triggerStep(trigger),index===0?"Quand":"Ou"));
    (Array.isArray(data.actions)?data.actions:[]).forEach((action,index)=>appendScenarioStep(flow,actionStep(action),index===0?"Alors":"Puis"));
    const actions=document.createElement("div");actions.className="scenario-dialog-actions";
    if(triggers.some(t=>t?.kind==="manual.only")&&data.enabled){
      const run=document.createElement("button");run.type="button";run.className="accent";run.textContent="Lancer";
      run.onclick=async()=>{dialog.close();await runScenarioManual(item)};
      actions.append(run);
    }
    const edit=document.createElement("button");edit.type="button";edit.textContent="Éditer";
    edit.onclick=()=>{dialog.close();pendingSuggestion=null;loadScenario(data,item.id)};
    actions.append(edit);
    body.append(head,flow,actions);
    if(typeof dialog.showModal==="function")dialog.showModal();
    else dialog.setAttribute("open","");
  }catch(error){notice(error.message||"Impossible d’ouvrir le scénario.",true)}
}
function renderScenarios(){
  const box=$("scenarios");box.replaceChildren();
  const all=byKind("automation");
  const showArchived=$("showArchivedScenarios")?.checked===true;
  const query=($("scenarioSearch")?.value||"").trim().toLowerCase();
  let items=showArchived?all:all.filter(item=>!isArchivedScenario(item));
  if(query)items=items.filter(item=>(item.data.name||"").toLowerCase().includes(query));
  const archivedCount=all.filter(isArchivedScenario).length;
  const search=document.createElement("input");
  search.type="search";search.id="scenarioSearch";search.placeholder="Recherche";
  search.value=$("scenarioSearch")?.value||"";search.className="scenario-search";
  search.oninput=()=>renderScenarios();
  box.append(search);
  if(archivedCount){
    const tools=document.createElement("label");tools.className="check-label scenario-archive-toggle";
    const cb=document.createElement("input");cb.type="checkbox";cb.id="showArchivedScenarios";cb.checked=showArchived;
    cb.onchange=()=>renderScenarios();
    tools.append(cb,document.createTextNode(" Voir les archivés ("+archivedCount+")"));
    box.append(tools);
  }
  if(!items.length){
    const empty=document.createElement("div");empty.className="empty-state";
    empty.textContent=query?"Aucun résultat.":all.length?"Aucun scénario actif. Activez « Voir les archivés » ou créez-en un.":"Aucun scénario pour le moment. Créez-en un ci-dessous.";
    box.append(empty);return;
  }
  const list=document.createElement("div");list.className="scenario-list-enki";
  items.forEach(item=>{
    const triggers=scenarioTriggers(item.data);
    const card=document.createElement("article");
    card.className="card scenario-row"+(item.data.enabled?"":" scenario-card--off");
    card.tabIndex=0;
    card.setAttribute("role","button");
    card.setAttribute("aria-label","Voir « "+(item.data.name||"scénario")+" »");
    const open=event=>{if(event.target.closest(".scenario-row-play,.icon-btn"))return;openScenarioDialog(item)};
    card.addEventListener("click",open);
    card.addEventListener("keydown",event=>{if(event.key==="Enter"||event.key===" "){event.preventDefault();openScenarioDialog(item)}});
    const body=document.createElement("div");body.className="scenario-row-body";
    const title=document.createElement("strong");title.textContent=item.data.name||"Scénario";
    const summary=document.createElement("small");summary.textContent=scenarioSummary(item.data);
    body.append(title,summary);
    const trail=document.createElement("div");trail.className="scenario-row-trail";
    if(triggers.some(t=>t?.kind==="manual.only")&&item.data.enabled){
      const play=iconButton("Lancer","play","accent scenario-row-play",async()=>runScenarioManual(item));
      play.addEventListener("click",event=>event.stopPropagation());
      trail.append(play);
    }
    const chevron=document.createElement("span");chevron.className="scenario-chevron";chevron.textContent="›";
    trail.append(chevron);
    card.append(body,trail);list.append(card);
  });
  box.append(list);
}
$("saveScenario").onclick=async()=>{try{
  const data=JSON.parse($("scenarioJson").value);
  const saved=await saveConfig("automation",data,selectedScenario);selectedScenario=saved.id;
  if(pendingSuggestion){await decideLearning(pendingSuggestion,"accepted");pendingSuggestion=null}
  notice("Scénario enregistré.");
}catch(e){notice(e.message,true)}};
async function simulateData(scenario){
  const t=scenarioTriggers(scenario)[0]||scenario.trigger;
  let payload={};
  if(t.kind==="device.changed"){
    const before=t.value===true?false:t.value===false?true:typeof t.value==="number"?t.value-1:"__before__";
    payload={deviceId:t.deviceId,previous:{[t.property]:before},current:{[t.property]:t.value}};
  }else if(t.kind.startsWith("network."))payload={networkDeviceId:t.networkDeviceId};
  else if(t.kind==="clock.at")payload={time:t.time,profile:t.profile};
  else if(t.kind==="sunrise"||t.kind==="sunset")payload={offsetMinutes:t.offsetMinutes||0};
  return api("simulate","POST",{scenario,event:{kind:t.kind,payload,key:requestUuid(),at:new Date().toISOString()}});
}
$("simulate").onclick=async()=>{try{$("simulation").textContent=JSON.stringify(await simulateData(JSON.parse($("scenarioJson").value)),null,2)}
  catch(e){notice(e.message,true)}};
$("connect").onclick=()=>{sessionStorage.setItem("localKey",$("key").value);syncSessionUi();refresh(true)};
$("pair").onclick=async()=>{try{await api("pair","POST",{seconds:60});notice("Association ouverte 60 secondes.")}catch(e){notice(e.message,true)}};
async function refreshMobileClients(){
  const clients=await api("mobile/clients");
  $("mobileClients").replaceChildren();
  clients.forEach(c=>entry($("mobileClients"),"Téléphone associé "+c.id+" · dernier accès "+(c.lastUsedAt||"jamais"),"Révoquer",async()=>{
    await api("mobile/clients/"+c.id,"DELETE");await refreshMobileClients();
  }));
}
$("mobilePair").onclick=async()=>{try{
  const result=await api("mobile/pair/open","POST",{});
  $("mobilePairInfo").textContent="Code : "+result.code+" · Empreinte SHA-256 : "+result.fingerprint;
  await refreshMobileClients();
}catch(e){notice(e.message,true)}};
$("send").onclick=async()=>{try{
  await api("actions","POST",{deviceId:$("actionDevice").value,property:$("actionProperty").value,value:JSON.parse($("actionValue").value)});
  notice("Commande publiée.");
}catch(e){notice(e.message,true)}};
const pageSections={
  accueil:["home"],
  pieces:["pieces"],
  automatisations:["automatisations"],
  plus:["plus"],
  mesures:["mesures"],
  activite:["activite"],
  sante:["sante"],
  sauvegarde:["sauvegarde"],
  reglages:["reglages"],
  presence:["presence"],
  mobile:["mobile"],
  action:["action"]
};
const pageAliases={overview:"accueil",appareils:"accueil",eclairage:"accueil",maison:"pieces",historique:"mesures",journal:"activite"};
const plusPages=new Set(["plus","reglages","presence","mobile","action","mesures","activite","sante","sauvegarde"]);
function showPage(){
  const requested=decodeURIComponent(location.hash.slice(1));
  const page=pageSections[requested]?requested:pageAliases[requested]||"accueil";
  syncSessionUi();
  for(const section of document.querySelectorAll("main > section"))
    section.hidden=!pageSections[page].includes(section.id);
  for(const link of document.querySelectorAll(".nav a")){
    const href=link.getAttribute("href");
    const active=href==="#"+page||(href==="#plus"&&plusPages.has(page)&&page!=="accueil"&&page!=="pieces"&&page!=="automatisations");
    if(active)link.setAttribute("aria-current","page");else link.removeAttribute("aria-current");
  }
  if(page==="mesures"){syncMetricDevices();loadMetricChart()}
  window.scrollTo(0,0);
}
$("metricReload")?.addEventListener("click",loadMetricChart);
["metricDevice","metricProperty","metricHours"].forEach(id=>$(id)?.addEventListener("change",loadMetricChart));
history.scrollRestoration="manual";
window.addEventListener("hashchange",showPage);
document.querySelectorAll('a[href^="#"]').forEach(link=>link.addEventListener("click",event=>{
  const route=link.getAttribute("href");
  if(!pageSections[route.slice(1)])return;
  event.preventDefault();
  if(location.hash!==route)history.pushState(null,"",route);
  showPage();
}));
window.addEventListener("load",()=>window.scrollTo(0,0));
syncSessionUi();
showPage();
if(sessionStorage.getItem("localKey"))refresh();
setInterval(()=>{if(key())refresh()},10000);
