using System;
using System.Linq;
using System.Collections.Generic;
using NFexp.Ground;
using NFexp.Launch;
using NFexp.Research;
using NFexp.Testing;
using NFexp.Payload;
using PioneerFramework;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Ships;
using RimWorld;
using UnityEngine;
using Verse;
using static NFexp.UI.FlightDesk;

namespace NFexp.UI;

public sealed partial class Window_NFexpLaunch : Window
{
    enum View { Facility, List, Flight, Dock, Transfer }
    sealed class Page
    {
        public Thing target = null!;
        public View view;
        public int hostId = -1;
        public int flight = -1;
        public int order = -1;
        public int filter;
        public bool details, repeat, selectedRecipe, manualFuel, selectingCargo;
        public EngineTestProjectKind recipe;
        public double multiplier = 1;
        public Thing? selected;
        public RocketDesignSpec? backup;
        /// <summary>装配中心意图：0=既有发射任务，1=制造独立航天器，2=运送已有成品（T1）。</summary>
        public int centerIntent;
        /// <summary>装配中心选中的已完成成品 craftId（T1 运送意图）。</summary>
        public int productCraftId = -1;
        public bool autoDeploy;
        public int deploySize = 60;
        /// <summary>T6 船站转运页：选中的对接关系、选中对象、数量文本与方向。</summary>
        public string transferRelationId = "";
        public int transferThingId = -1;
        public string transferCount = "";
        public bool transferToStation = true;
        public Vector2 scroll;
    }
    readonly Stack<Page> back = new();
    readonly Map map;
    Page page = new();
    readonly List<(Rect rect, Action<Rect> draw)> rows = new();
    float width, y;
    string primary = "", note = "";
    Action? submit, deferred;
    static readonly Color Accent = new(0.49f, 0.86f, 0.84f);
    static readonly Color Warn = new(1f, 0.77f, 0.44f);
    static readonly Color Muted = new(0.75f, 0.8f, 0.84f);
    static readonly Color Fill = new(1f,1f,1f,0.055f);
    public override Vector2 InitialSize => new(Mathf.Min(760f, Verse.UI.screenWidth - 30f), Mathf.Min(654f, Verse.UI.screenHeight - 34f));
    public Window_NFexpLaunch(CompLaunchPad pad) : this(pad.parent, false) { }
    public Window_NFexpLaunch(Thing target, bool list)
    {
        map = target.Map;
        closeOnAccept = false;
        closeOnCancel = true;
        doCloseX = false;
        forcePause = false;
        draggable = true;
        absorbInputAroundWindow = true;
        page = For(target, list);
    }
    static Page For(Thing t, bool list = false) => new()
    {
        target = t, view = list ? View.List : View.Facility,
        order = list ? -1 : t.TryGetComp<CompLaunchPad>()?.CurrentOrder?.orderId ?? -1
    };
    public void Show(Thing t, bool list = false) => Push(For(t, list));
    void Push(Page next)
    {
        if (back.Count < 32) back.Push(page);
        page = next;
    }
    void Back()
    {
        if (back.Count == 0) Close();
        else page = back.Pop();
    }
    public override void OnCancelKeyPressed()
    {
        Event.current.Use();
        Back();
    }

    void Jump(Thing t)
    {
        Close();
        Locate(t);
    }
    void Confirm(string prompt, Action yes, bool destructive = false)
    {
        var here = page;
        Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(prompt, () =>
        {
            if (IsOpen && here == page && Find.CurrentMap == map) yes();
        }, destructive));
    }

    void Main(string label, Action? action, string hint = "")
    {
        primary = label;
        submit = action;
        note = hint;
    }

    void Add(float height, Action<Rect> draw)
    {
        rows.Add((new Rect(0, y, width, height), draw));
        y += height + 5;
    }

    static void TextAt(Rect r, string value, Color color, TextAnchor anchor = TextAnchor.MiddleLeft)
    {
        var old = GUI.color;
        var prev = Text.Anchor;
        Text.Anchor = anchor;
        GUI.color = color;
        Widgets.Label(r, value);
        GUI.color = old;
        Text.Anchor = prev;
    }

    void Section(string label) => Add(28, r =>
    {
        Widgets.DrawBoxSolid(new Rect(0,r.y+5,3,18), Accent);
        TextAt(new Rect(12,r.y,width-12,28), label, Accent);
    });

    void Line(string text, Color? color = null)
    {
        Add(Mathf.Max(24f, Text.CalcHeight(text, width - 24f) + 4), r =>
            TextAt(new Rect(12,r.y,width-24,r.height), text, color ?? Muted));
    }

    void Row(string title, string value = "", string button = "", Action? action = null, Color? color = null,
        string secondary = "", Action? onSecondary = null)
    {
        float limit = width * (secondary.Length == 0 ? 0.43f : 0.24f);
        float ButtonWidth(string label) => label.Length == 0 ? 0 : Mathf.Clamp(Text.CalcSize(label).x+26, 76, limit);
        float bw = ButtonWidth(button);
        float sw = ButtonWidth(secondary);
        float tw = width - bw - (sw > 0 ? sw + 6 : 0) - 32;
        float th = Mathf.Max(22,Text.CalcHeight(title, tw));
        float vh = value.Length == 0 ? 0 : Text.CalcHeight(value, tw);
        float bh = bw == 0 ? 0 : Mathf.Max(32,Text.CalcHeight(button,bw-12)+8);
        if (sw > 0) bh = Mathf.Max(bh,Text.CalcHeight(secondary,sw-12)+8);
        Add(Mathf.Max(th+vh+12,bh+12), r =>
        {
            Widgets.DrawBoxSolid(r, Fill);
            var top = r.y + (r.height - th - vh) * 0.5f;
            TextAt(new Rect(12,top,tw,th), title, color ?? Color.white);
            if (vh > 0) TextAt(new Rect(12,top+th,tw,vh),value,Muted);
            if (sw > 0 && Click(new Rect(width-bw-sw-14,r.center.y-bh/2,sw,bh),secondary,onSecondary != null))
                deferred = onSecondary;
            if (bw > 0 && Click(new Rect(width-bw-8,r.center.y-bh/2,bw,bh),button,action != null))
                deferred = action;
        });
    }

    static bool Click(Rect r, string text, bool enabled = true, bool selected = false)
    {
        var old = GUI.color;
        if (selected) GUI.color = Accent;
        if (!enabled) GUI.color = Muted;
        bool pressed = Widgets.ButtonText(r,text,true,true,enabled);
        GUI.color = old;
        if (selected) Widgets.DrawBoxSolid(new Rect(r.x+3,r.yMax-3,r.width-6,2),Accent);
        return pressed && enabled;
    }

    void Choices(params (string label, Action? click, bool active)[] choices)
    {
        float cell = (width+6f)/choices.Length;
        float height = Mathf.Max(34,choices.Max(c => Text.CalcHeight(c.label,cell-18)+8));
        Add(height, r =>
        {
            for (int i=0;i<choices.Length;i++)
            {
                var item=choices[i];
                if (Click(new Rect(i*cell,r.y,cell-6,height),item.label,item.click!=null,item.active))
                    deferred = item.click;
            }
        });
    }

    void Progress(float fraction)
    {
        Add(7, r =>
        {
            Widgets.DrawBoxSolid(r,Fill);
            r.width *= Mathf.Clamp01(fraction);
            Widgets.DrawBoxSolid(r,Accent);
        });
    }

    void Details(Action content)
    {
        Row(T("Engineering"), "",page.details ? T("Hide") : T("Expand"),()=>page.details=!page.details);
        if (page.details) content();
    }

    public override void DoWindowContents(Rect r)
    {
        if (Find.CurrentMap != map || map == null) { Close(); return; }
        var font=Text.Font;
        var anchor=Text.Anchor;
        bool wrap=Text.WordWrap;
        var color=GUI.color;
        try
        {
            Text.Font=GameFont.Small;
            Text.Anchor=TextAnchor.UpperLeft;
            Text.WordWrap=true;
            width=r.width-22;
            y=0;
            rows.Clear();
            deferred=submit=null;
            primary=note="";
            Thing t=page.target;
            string title=page.view==View.List ? T("Projects") : page.view==View.Flight ? T("Flight") : page.view==View.Dock ? T("Docking") : page.view==View.Transfer ? T("Transfer") : Name(t);
            if (page.view == View.List) DrawList();
            else if (page.view == View.Flight) DrawFlight();
            else if (page.view == View.Dock) DrawDocking();
            else if (page.view == View.Transfer) DrawTransfer();
            else if (!Valid(t)) Line(T("Gone"),Warn);
            else if (t.TryGetComp<CompEngineStand>() is { } stand) DrawStand(stand);
            else if (t.TryGetComp<CompEngineTestConsole>() is { } tc) DrawTestConsole(tc);
            else if (t.TryGetComp<CompAssemblyCenter>() is { } center) DrawCenter(center);
            else if (t.TryGetComp<CompLaunchPad>() is { } pad) DrawPad(pad);
            else if (t.TryGetComp<CompLaunchConsole>() is { } console) DrawConsole(console);
            else if (t.TryGetComp<CompPropellantStore>() is { } tank) DrawTank(tank);
            if (Click(new Rect(0,2,80,32),back.Count>0 ? T("Back") : T("Close"))) { Back(); return; }
            if (page.view != View.List && Click(new Rect(r.width-116,2,116,32),T("Projects"))) { Show(t,true); return; }
            Text.Font=GameFont.Medium;
            float titleWidth=r.width-218;
            if (Text.CalcSize(title).x>titleWidth) Text.Font=GameFont.Small;
            float titleHeight=Mathf.Max(38,Text.CalcHeight(title,titleWidth)+4);
            TextAt(new Rect(93,0,titleWidth,titleHeight),title,Color.white);
            Text.Font=GameFont.Small;
            float top=titleHeight+17;
            Widgets.DrawBoxSolid(new Rect(0,top-10,r.width,1),Fill);
            float bw=Mathf.Clamp(Text.CalcSize(primary).x+44,Mathf.Min(185,r.width*0.56f),r.width*0.56f);
            float nw=r.width-bw-15;
            float fh=primary.Length==0 ? 0 : Mathf.Max(60,Text.CalcHeight(note,nw)+18,Text.CalcHeight(primary,bw-18)+24);
            var outer=new Rect(0,top,r.width,Mathf.Max(20,r.height-top-fh));
            Widgets.BeginScrollView(outer,ref page.scroll,new Rect(0,0,width,Mathf.Max(y,outer.height)));
            try
            {
                float lastVisible=page.scroll.y+outer.height;
                foreach (var row in rows)
                    if (row.rect.yMax>=page.scroll.y && row.rect.y<=lastVisible) row.draw(row.rect);
            }
            finally { Widgets.EndScrollView(); }
            if (fh>0)
            {
                Widgets.DrawBoxSolid(new Rect(0,r.height-fh+5,r.width,1),Fill);
                TextAt(new Rect(2,r.height-fh+10,nw,fh-12),note,submit == null ? Warn : Muted);
                if (Click(new Rect(r.width-bw,r.height-fh+14,bw,fh-18),primary,submit!=null,submit!=null))
                    deferred = submit;
            }
        }
        finally { Text.Font=font; Text.Anchor=anchor; Text.WordWrap=wrap; GUI.color=color; }
        deferred?.Invoke();
    }
}
