package app.stopwatch.pocket;

interface SyncHost {
    void screen(boolean visible);
    void bubbleChanged();
    String status();
    String summary();
    void observe(Runnable update,boolean add);
    void habitica(android.app.Activity owner);
    void telegram(android.app.Activity owner);
    void telegramTask(String profile,String id);
    void taskChanged(String profile,String id,boolean created);
    void settings(android.app.Activity owner);
}
