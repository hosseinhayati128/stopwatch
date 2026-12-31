package app.stopwatch.pocket;

final class PanelSize {
    static final int MIN_WIDTH=284, MIN_HEIGHT=324;

    // Sizes are saved in dp so density changes do not alter the preferred size.
    static int resize(int startPx,float deltaPx,float density,int minDp,int availablePx) {
        int limit=(int)(availablePx/density);
        return Math.max(minDp,Math.min(limit,Math.round((startPx+deltaPx)/density)));
    }
}
