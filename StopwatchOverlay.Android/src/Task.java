package app.stopwatch.pocket;

import java.util.*;

final class Task {
    final String id, title, day;
    final boolean done;
    final int priority;
    final List<Step> steps;

    static final class Step {
        final String text;
        final boolean done;
        Step(String text,boolean done) {
            this.text=text.trim();
            if(this.text.isEmpty()) throw new IllegalArgumentException("Empty subtask");
            this.done=done;
        }
    }

    Task(String id, String title, String day, boolean done) {
        this(id,title,day,done,3,Collections.emptyList());
    }

    private Task(String id,String title,String day,boolean done,int priority,List<Step> steps) {
        this.id = id;
        this.title = title.trim();
        if (this.title.isEmpty()) throw new IllegalArgumentException("Empty title");
        this.day = day;
        this.done = done;
        if(priority<1 || priority>10) throw new IllegalArgumentException("Invalid priority");
        this.priority=priority;
        this.steps=steps;
    }

    static String today() {
        Calendar c = Calendar.getInstance(TimeZone.getDefault(), Locale.US);
        return Integer.toString(c.get(Calendar.YEAR)*10000 + (c.get(Calendar.MONTH)+1)*100
                + c.get(Calendar.DAY_OF_MONTH));
    }

    Task toggle() { return new Task(id,title,day,!done,priority,steps); }
    Task edit(String text,String date) { return new Task(id,text,date,done,priority,steps); }
    Task rank(int n) { return new Task(id,title,day,done,n,steps); }

    Task changeStep(int index,Step step) {
        List<Step> updated=new ArrayList<>(steps);
        if(step==null) updated.remove(index);
        else if(index==steps.size()) updated.add(step);
        else updated.set(index,step);
        return new Task(id,title,day,done,priority,updated);
    }

    int completedSteps() {
        int count=0;
        for(Step s:steps) if(s.done) count++;
        return count;
    }

    // Keep the original record for plain tasks. Lengths allow arbitrary punctuation and Unicode.
    String encode() {
        if(priority==3 && steps.isEmpty()) return (done ? "1" : "0") + day + ":" + title;
        StringBuilder out=new StringBuilder("@").append(priority).append(':').append(day).append(':');
        out.append(done?'1':'0').append(title.length()).append(':').append(title);
        for(Step s:steps) out.append(s.done?'1':'0').append(s.text.length()).append(':').append(s.text);
        return out.toString();
    }

    static Task decode(String id, String value) {
        int split = value.indexOf(':');
        if(value.startsWith("@")) {
            int priority=Integer.parseInt(value.substring(1,split));
            int endDay=value.indexOf(':',split+1);
            int pos=endDay+1;
            List<Step> fields=new ArrayList<>();
            while(pos<value.length()) {
                int colon=value.indexOf(':',pos+1);
                int end=colon+1+Integer.parseInt(value.substring(pos+1,colon));
                fields.add(new Step(value.substring(colon+1,end),value.charAt(pos)=='1'));
                pos=end;
            }
            Step parent=fields.remove(0);
            return new Task(id,parent.text,value.substring(split+1,endDay),parent.done,priority,fields);
        }
        return new Task(id, value.substring(split+1), value.substring(1, split), value.startsWith("1"));
    }

    static List<Task> select(Map<String, ?> records, String filter) {
        return select(records,filter,null);
    }

    // A null order selects priority mode. An empty manual order keeps newest-first ties.
    static List<Task> select(Map<String, ?> records, String filter,String order) {
        return select(records,filter,order,Collections.emptySet());
    }

    static List<Task> select(Map<String, ?> records,String filter,String order,Set<String> pins) {
        return select(records,filter,order,pins,"");
    }

    static List<Task> select(Map<String, ?> records,String filter,String order,Set<String> pins,String front) {
        List<Task> tasks = new ArrayList<>();
        Map<String,Integer> positions=new HashMap<>();
        if(order!=null && !order.isEmpty()) {
            for(String key:order.split(",")) positions.put(key,positions.size());
        }
        if(!front.isEmpty()) {
            String[] newest=front.split(",");
            for(int i=0;i<newest.length;i++) positions.put(newest[i],i-newest.length);
        }
        for (Map.Entry<String, ?> item : records.entrySet()) {
            Task t = decode(item.getKey(), (String)item.getValue());
            if (filter == null || filter.equals(t.day)) tasks.add(t);
        }
        Collections.sort(tasks,(a,b)->{
            if(a.done!=b.done) return a.done ? 1 : -1;
            int pinned=Boolean.compare(pins.contains(b.id),pins.contains(a.id));
            if(pinned!=0) return pinned;
            Integer left=positions.get(a.id),right=positions.get(b.id);
            int diff=Integer.compare(left!=null ? left : order==null ? a.priority : Integer.MAX_VALUE,
                                     right!=null ? right : order==null ? b.priority : Integer.MAX_VALUE);
            return diff!=0 ? diff : b.id.compareTo(a.id);
        });
        return tasks;
    }

    // Swap only the two visible neighbours. Preserve hidden tasks when moving in Today.
    static String swap(List<Task> all,String a,String b) {
        int i=-1,j=-1;
        for(int k=0;k<all.size();k++) {
            if(all.get(k).id.equals(a)) i=k;
            if(all.get(k).id.equals(b)) j=k;
        }
        if(i<0 || j<0 || all.get(i).done!=all.get(j).done) return null;
        Collections.swap(all,i,j);
        return orderOf(all);
    }

    static String orderOf(List<Task> all) {
        StringBuilder order=new StringBuilder();
        for(Task task:all) {
            if(order.length()>0) order.append(',');
            order.append(task.id);
        }
        return order.toString();
    }
}
