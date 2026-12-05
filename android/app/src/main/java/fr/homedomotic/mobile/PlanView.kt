package fr.homedomotic.mobile

import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Path
import android.view.MotionEvent
import android.view.View
import org.json.JSONArray

/** Éditeur natif du plan : toucher pour tracer, déplacer les sommets pour corriger. */
class PlanView(context: Context):View(context) {
    private val fill=Paint(3).apply {color=Color.rgb(37,86,122);style=Paint.Style.FILL}
    private val stroke=Paint(3).apply {color=Color.rgb(130,200,240);style=Paint.Style.STROKE;strokeWidth=3f}
    private val pointPaint=Paint(3).apply {color=Color.rgb(255,205,100)}
    private val label=Paint(3).apply {color=Color.WHITE;textSize=28f}
    var rooms: List<ConfigDocument> = emptyList();set(value){field=value;invalidate()}
    var selectedRoom: ConfigDocument? = null;set(value) {
        field=value
        points.clear()
        val polygon=value?.data?.optJSONArray("polygon")
        if(polygon!=null)for(i in 0 until polygon.length()){
            val p=polygon.getJSONArray(i);points+=Pair(p.getDouble(0).toFloat(),p.getDouble(1).toFloat())
        }
        invalidate()
    }
    private val points=mutableListOf<Pair<Float,Float>>()
    private var dragging=-1
    fun polygon():JSONArray=JSONArray().also {array->
        points.forEach { array.put(JSONArray().put(it.first.toDouble()).put(it.second.toDouble())) }
    }
    fun clearDraft(){selectedRoom=null;points.clear();invalidate()}
    override fun onDraw(canvas: Canvas) {
        super.onDraw(canvas);canvas.drawColor(Color.rgb(15,29,47))
        for(room in rooms){
            val polygon=room.data.optJSONArray("polygon")?:continue
            val pts=(0 until polygon.length()).map { i -> polygon.getJSONArray(i).let {Pair(it.getDouble(0).toFloat(),it.getDouble(1).toFloat())} }
            drawPolygon(canvas,pts)
            if(pts.isNotEmpty()){
                canvas.drawText(room.data.optString("name"),x(pts.map { it.first }.average().toFloat()),y(pts.map { it.second }.average().toFloat()),label)
            }
        }
        if(points.isNotEmpty()){
            drawPolygon(canvas,points)
            points.forEach {canvas.drawCircle(x(it.first),y(it.second),12f,pointPaint)}
        }
    }
    private fun drawPolygon(canvas: Canvas,pts: List<Pair<Float,Float>>) {
        if(pts.isEmpty())return
        val path=Path().apply {
            moveTo(x(pts[0].first),y(pts[0].second))
            pts.drop(1).forEach {lineTo(x(it.first),y(it.second))}
            if(pts.size>=3)close()
        }
        if(pts.size>=3)canvas.drawPath(path,fill)
        canvas.drawPath(path,stroke)
    }
    private fun x(value: Float)=value/100f*width
    private fun y(value: Float)=value/62.5f*height
    override fun onTouchEvent(event: MotionEvent):Boolean {
        val px=(event.x/width*100f).coerceIn(0f,100f)
        val py=(event.y/height*62.5f).coerceIn(0f,62.5f)
        when(event.actionMasked){
            MotionEvent.ACTION_DOWN -> {
                dragging=points.indexOfFirst {kotlin.math.hypot(x(it.first)-event.x,y(it.second)-event.y)<28f}
                return true
            }
            MotionEvent.ACTION_MOVE -> {if(dragging>=0){points[dragging]=px to py;invalidate()};return true}
            MotionEvent.ACTION_UP -> {
                if(dragging<0)points+=px to py else points[dragging]=px to py
                dragging=-1;invalidate();return true
            }
        }
        return true
    }
}
