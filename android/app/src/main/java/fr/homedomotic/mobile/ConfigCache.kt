package fr.homedomotic.mobile

import android.content.Context
import android.database.sqlite.SQLiteDatabase
import android.database.sqlite.SQLiteOpenHelper
import org.json.JSONArray
import org.json.JSONObject
import java.time.Instant
import java.util.UUID

/** Cache local et file des éditions faites sans connexion. */
class ConfigCache(context: Context):SQLiteOpenHelper(context,"homedomotic-cache.db",null,1) {
    private val prefs=context.getSharedPreferences("home",Context.MODE_PRIVATE)
    private val origin=prefs.getString("origin",null) ?: UUID.randomUUID().toString().also {
        prefs.edit().putString("origin",it).apply()
    }
    override fun onCreate(db: SQLiteDatabase) {
        db.execSQL("create table config_items(home_id text not null,id text primary key,kind text not null,data text not null,edited_at text not null,deleted integer not null,origin text not null,dirty integer not null)")
        db.execSQL("create table presets(id text primary key,body text not null)")
    }
    override fun onUpgrade(db: SQLiteDatabase,oldVersion: Int,newVersion: Int) {}
    fun saveHome(home: Home){prefs.edit().putString("home_id",home.id).putString("home_name",home.name).apply()}
    fun home():Home?=prefs.getString("home_id",null)?.let {Home(it,prefs.getString("home_name","Appartement")!!)}
    fun clearHome() { prefs.edit().remove("home_id").remove("home_name").apply() }
    fun saveSuggestions(homeId: String, suggestions: JSONArray) {
        prefs.edit().putString("learning:$homeId",suggestions.toString()).apply()
    }
    fun suggestions(homeId: String): JSONArray = JSONArray(prefs.getString("learning:$homeId","[]"))
    fun saveDevices(homeId: String,devices: List<Device>) {
        val rows=JSONArray();devices.forEach { rows.put(JSONObject().put("id",it.id).put("name",it.name).put("state",it.state)
            .put("availability",it.availability).put("powerProbablyCut",it.powerProbablyCut).put("stateFresh",it.stateFresh)
            .put("capabilities",it.capabilities)) }
        prefs.edit().putString("devices:$homeId",rows.toString()).apply()
    }
    fun devices(homeId: String):List<Device> {
        val rows=JSONArray(prefs.getString("devices:$homeId","[]"))
        return (0 until rows.length()).map { i -> rows.getJSONObject(i).let { Device(it.getString("id"),it.getString("name"),it.getString("state"),
            it.optString("availability","unknown"),it.optBoolean("powerProbablyCut"),it.optBoolean("stateFresh",true),
            it.optJSONArray("capabilities") ?: JSONArray()) } }
    }
    fun list(homeId: String,kind: String?=null,includeDeleted: Boolean=false):List<ConfigDocument> {
        val result=mutableListOf<ConfigDocument>()
        val clause=buildString {append("home_id=?");if(kind!=null)append(" and kind=?");if(!includeDeleted)append(" and deleted=0")}
        val args=if(kind!=null)arrayOf(homeId,kind)else arrayOf(homeId)
        readableDatabase.query("config_items",arrayOf("id","kind","data","edited_at","deleted","origin"),clause,args,null,null,"edited_at desc").use { c ->
            while(c.moveToNext())result+=ConfigDocument(c.getString(0),c.getString(1),JSONObject(c.getString(2)),c.getString(3),c.getInt(4)!=0,c.getString(5))
        }
        return result
    }
    fun saveLocal(homeId: String,kind: String,data: JSONObject,id: String?=null):ConfigDocument {
        val item=ConfigDocument(id?:UUID.randomUUID().toString(),kind,data,Instant.now().toString(),false,"android:$origin")
        write(homeId,item,true);return item
    }
    fun deleteLocal(homeId: String,item: ConfigDocument) {
        write(homeId,item.copy(editedAt=Instant.now().toString(),deleted=true,origin="android:$origin"),true)
    }
    private fun write(homeId: String,item: ConfigDocument,dirty: Boolean) {
        val values=android.content.ContentValues().apply {
            put("home_id",homeId);put("id",item.id);put("kind",item.kind);put("data",item.data.toString())
            put("edited_at",item.editedAt);put("deleted",if(item.deleted)1 else 0)
            put("origin",item.origin);put("dirty",if(dirty)1 else 0)
        }
        writableDatabase.insertWithOnConflict("config_items",null,values,SQLiteDatabase.CONFLICT_REPLACE)
    }
    private fun pending(homeId: String):List<ConfigDocument> {
        val ids=mutableSetOf<String>()
        readableDatabase.query("config_items",arrayOf("id"),"home_id=? and dirty=1",arrayOf(homeId),null,null,null).use { c ->
            while(c.moveToNext())ids+=c.getString(0)
        }
        return list(homeId,includeDeleted=true).filter { it.id in ids }
    }
    fun sync(api: MobileApi,homeId: String) {
        val remote=api.configItems(homeId).associateBy { it.id }
        val pendingItems=pending(homeId)
        for(local in pendingItems) {
            val other=remote[local.id]
            val remoteWins=other!=null&&(other.deleted||Instant.parse(other.editedAt).isAfter(Instant.parse(local.editedAt))||
                other.editedAt==local.editedAt&&other.origin>=local.origin)
            if(remoteWins)write(homeId,other!!,false)
            else api.upsertConfig(homeId,local)
        }
        val localItems=list(homeId,includeDeleted=true).associateBy { it.id }
        val pendingIds=pendingItems.mapTo(mutableSetOf()) { it.id }
        api.configItems(homeId).forEach { other ->
            val local=localItems[other.id]
            if(local==null||local.id !in pendingIds ||
                other.deleted||Instant.parse(other.editedAt).isAfter(Instant.parse(local.editedAt))||
                other.editedAt==local.editedAt&&other.origin>=local.origin)write(homeId,other,false)
        }
        val presets=api.presets()
        for(p in presets) {
            val data=JSONObject().put("id",p.id).put("title",p.title).put("description",p.description)
                .put("parameters",p.parameters).put("template",p.template)
            val values=android.content.ContentValues().apply {put("id",p.id);put("body",data.toString())}
            writableDatabase.insertWithOnConflict("presets",null,values,SQLiteDatabase.CONFLICT_REPLACE)
        }
    }
    fun presets():List<PresetDocument> {
        val result=mutableListOf<PresetDocument>()
        readableDatabase.query("presets",arrayOf("body"),null,null,null,null,"id").use { c ->
            while(c.moveToNext()){val p=JSONObject(c.getString(0));result+=PresetDocument(p.getString("id"),p.getString("title"),p.getString("description"),p.getJSONArray("parameters"),p.getJSONObject("template"))}
        }
        return result
    }
}
