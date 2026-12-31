package app.stopwatch.pocket;

interface SyncHost {
    void screen(boolean visible);
    void bubbleChanged();
    String status();
    void settings(android.app.Activity owner);
}
