package app.stopwatch.pocket;

import java.util.*;

public class TaskTest {
    public static void main(String[] args) {
        assert PanelSize.resize(504,150,1.5f,284,900)==436;
        assert PanelSize.resize(636,-500,1.5f,324,900)==324;
        assert PanelSize.resize(504,800,1.5f,284,750)==500;
        assert PanelSize.resize(426,0,1.5f,284,426)==284;
        String day = Task.today();
        assert day.length() == 8;
        Task a = new Task("100", "  خرید: milk ☕ ", day, false);
        Task b = Task.decode(a.id, a.toggle().encode());
        assert b.done && !b.toggle().done && b.title.equals("خرید: milk ☕") && b.day.equals(day);
        Map<String,String> rows = new HashMap<>();
        rows.put("100", a.encode());
        rows.put("101", new Task("101", "Later", "", false).encode());
        rows.put("102", new Task("102", "Yesterday", "20010101", false).encode());
        assert Task.select(rows, null).get(0).id.equals("102");
        assert Task.select(rows, day).size() == 1;
        rows.put("102", new Task("102", "Edited", day, true).encode());
        assert Task.select(rows, day).get(1).title.equals("Edited");
        assert Task.select(rows, "20010101").isEmpty();
        rows.remove("100");
        assert Task.select(rows, null).size() == 2;
        try {
            new Task("1", "  ", "", false);
            throw new AssertionError();
        } catch (IllegalArgumentException expected) {}
        assert Task.decode("100","0:legacy:☕").priority==3;
        Task parent=a.rank(10).changeStep(0,new Task.Step("یک:💡",true))
                .changeStep(1,new Task.Step("two\n:3",false));
        Task restored=Task.decode("100",parent.toggle().edit("updated",day).encode());
        assert restored.priority==10 && restored.done && restored.completedSteps()==1;
        assert restored.steps.get(0).text.equals("یک:💡") && restored.steps.get(1).text.equals("two\n:3");
        assert restored.changeStep(1,new Task.Step("changed",true)).completedSteps()==2;
        assert restored.changeStep(0,null).steps.size()==1 && restored.steps.size()==2;
        rows.put("100",parent.encode());
        rows.put("102",new Task("102","finished",day,true).rank(1).encode());
        rows.put("103",new Task("103","first",day,false).rank(1).encode());
        assert Task.select(rows,null).get(0).id.equals("103");
        assert Task.select(rows,null).get(3).id.equals("102");
        String order=Task.swap(Task.select(rows,null,""),"103","100");
        assert order.equals("100,101,103,102");
        assert Task.select(rows,day,order).get(0).id.equals("100");
        assert Task.select(rows,null,order).get(1).id.equals("101");
        assert Task.orderOf(Task.select(rows,null,"")).equals("103,101,100,102");
        assert Task.swap(Task.select(rows,null,order),"100","102")==null;
        for(int rank=1;rank<=10;rank++) assert Task.decode("100",a.rank(rank).encode()).priority==rank;
        Set<String> pins=new HashSet<>(Arrays.asList("100","102"));
        assert Task.select(rows,null,null,pins).get(0).id.equals("100");
        assert Task.orderOf(Task.select(rows,null,"",pins)).equals("100,103,101,102");
        assert Task.select(rows,day,null,pins).get(0).id.equals("100");
        pins.clear();
        assert Task.orderOf(Task.select(rows,null,"",pins)).equals("103,101,100,102");
        for(String sort:new String[]{null,order}) {
            assert Task.orderOf(Task.select(rows,null,sort,pins,"101,100,")).equals("101,100,103,102");
            assert Task.orderOf(Task.select(rows,day,sort,Collections.singleton("103"),"101,100,")).equals("103,100,102");
        }
        System.out.println("Task tests passed");
    }
}
