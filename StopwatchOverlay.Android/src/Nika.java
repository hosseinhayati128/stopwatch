package app.stopwatch.pocket;

import android.content.Context;
import android.graphics.*;
import android.graphics.drawable.Drawable;
import android.view.View;
import android.text.TextPaint;
import android.text.style.MetricAffectingSpan;

final class Nika {
    static final int NAVY=0xff03283e, IVORY=0xfffff0d3, GOLD=0xffe6ba50,
            BRASS=0xffa87932, CARD=0xffffeabe, MUTED=0xff465856;
    static final String[] NAMES={"Nika Classic","Nika Pixel Voyage","Pocket Dark"};
    static final int CLASSIC=0, PIXEL=1, DARK=2;

    // createFromAsset uses Android's typeface cache. Only Nika panels request these faces.
    static Typeface font(View view,String name) {
        return Typeface.createFromAsset(view.getContext().getAssets(),name+".ttf");
    }

    static final class CountSpan extends MetricAffectingSpan {
        private final Typeface face;
        private final float size;
        CountSpan(Typeface face,float size) { this.face=face; this.size=size; }
        @Override public void updateMeasureState(TextPaint p) { p.setTypeface(face); p.setTextSize(size); }
        @Override public void updateDrawState(TextPaint p) { updateMeasureState(p); }
    }

    static int selected(Context c) {
        return c.getSharedPreferences("appearance",0).getInt("theme",CLASSIC);
    }

    // Only an open panel needs the map textures. The bubble loads the small emblem alone.
    static Frame paper(View owner, boolean pixel) {
        Frame f=new Frame(owner,pixel,0xfff4d79a,GOLD);
        f.paper=owner.getContext().getDrawable(R.drawable.parchment);
        f.chart=owner.getContext().getDrawable(R.drawable.chart);
        return f;
    }

    static final class Frame extends Drawable {
        private final Path outline=new Path(), inner=new Path();
        private final Paint brush=new Paint();
        private final int fill, border;
        private final boolean pixel;
        private final float scale;
        private Drawable paper,chart;
        private int header;

        Frame(View owner,boolean pixel,int fill,int border) {
            scale=owner.getResources().getDisplayMetrics().density;
            this.pixel=pixel;
            this.fill=fill;
            this.border=border;
            brush.setAntiAlias(!pixel);
        }

        void headerHeight(int height) {
            if (header==height) return;
            header=height;
            invalidateSelf();
        }

        @Override protected void onBoundsChange(Rect bounds) {
            RectF r=new RectF(bounds);
            r.inset(scale/2,scale/2);
            outline(outline,r);
            if (paper!=null || (fill==NAVY && border==GOLD) || (pixel && border==BRASS)) {
                r.inset(2*scale,2*scale);
                outline(inner,r);
            }
        }

        private void outline(Path outline,RectF r) {
            outline.reset();
            if (!pixel) {
                float radius=scale*(paper==null ? 3 : 9);
                outline.addRoundRect(r,radius,radius,Path.Direction.CW);
                return;
            }
            // Same two steps per corner as the desktop TodoFrame. Align steps to pixels.
            float s=Math.max(1,Math.round(Math.min(4*scale,Math.min(r.width(),r.height())/12)));
            float l=r.left,t=r.top,x=r.right,y=r.bottom;
            outline.moveTo(l+2*s,t);
            outline.lineTo(x-2*s,t); outline.lineTo(x-2*s,t+s);
            outline.lineTo(x-s,t+s); outline.lineTo(x-s,t+2*s); outline.lineTo(x,t+2*s);
            outline.lineTo(x,y-2*s); outline.lineTo(x-s,y-2*s); outline.lineTo(x-s,y-s);
            outline.lineTo(x-2*s,y-s); outline.lineTo(x-2*s,y); outline.lineTo(l+2*s,y);
            outline.lineTo(l+2*s,y-s); outline.lineTo(l+s,y-s); outline.lineTo(l+s,y-2*s);
            outline.lineTo(l,y-2*s); outline.lineTo(l,t+2*s); outline.lineTo(l+s,t+2*s);
            outline.lineTo(l+s,t+s); outline.lineTo(l+2*s,t+s);
            outline.close();
        }

        void clipInterior(Canvas c) { c.clipPath(inner); }

        @Override public void draw(Canvas c) {
            Rect b=getBounds();
            brush.setStyle(Paint.Style.FILL);
            brush.setColor(fill);
            c.drawPath(outline,brush);
            if (paper!=null) {
                int save=c.save();
                c.clipPath(outline);
                paper.setBounds(b.left,b.top,b.right,b.bottom);
                paper.draw(c);
                c.drawColor(0x5af4d79a);
                if (header>0) {
                    chart.setBounds(b.left,b.top,b.right,header);
                    chart.draw(c);
                    brush.setColor(GOLD);
                    c.drawRect(b.left,header-scale,b.right,header,brush);
                }
                c.restoreToCount(save);
            }
            brush.setStyle(Paint.Style.STROKE);
            brush.setColor(border);
            brush.setStrokeWidth(border==NAVY ? 1.7f*scale : scale);
            c.drawPath(outline,brush);
            if(!inner.isEmpty()) {
                brush.setColor(paper!=null ? 0xbaf6d77a : 0xabe6ba50);
                brush.setStrokeWidth(Math.max(1,scale*.65f));
                c.drawPath(inner,brush);
            }
        }
        @Override public void setAlpha(int a) { brush.setAlpha(a); }
        @Override public void setColorFilter(ColorFilter f) { brush.setColorFilter(f); }
        @Override public int getOpacity() { return PixelFormat.TRANSLUCENT; }
    }
}
