using UnityEngine;
using UnityEngine.UI;
using Box = UnityEngine.Rect;
using static Sango.Tools.StudioUI;

namespace Sango.Tools
{
    public partial class MapEditor
    {
        sealed class Studio
        {
            readonly MapEditor editor;
            readonly Canvas canvas;
            readonly StudioOverlay overlay;
            readonly RectTransform root, home, workspace, veil;
            readonly StudioGraphic header, rail, drawer, dialog, toast, hint, badge, badgeLine, shade;
            readonly Text documentLabel, heading, dialogTitle, tip, message, brand;
            readonly ActionButton[] tools = new ActionButton[ToolNames.Length], commands = new ActionButton[6];
            readonly ActionButton hide, pageUp, pageDown, close, resume;
            readonly StudioGraphic symbol;
            readonly StudioForm modal;
            internal readonly StudioForm Panel;
            readonly RawImage landscape;
            readonly Text title, series;
            readonly StudioGraphic seal, flourish;
            readonly ActionButton open, create, scenario, settings, back;
            readonly CanvasGroup baseGroup;
            readonly MapEditorWindows windows;
            MapWorkspaceLayout layout;
            int lastKey=-1, pixelsX, pixelsY;
            float dialogHeight, poll;
            Tool currentTool;
            Drawer currentDrawer;
            bool ready;

            internal Studio(MapEditor e)
            {
                editor=e;
                windows=e.windows;
                root=Node(e.transform,"地图工坊 · uGUI");
                canvas=root.gameObject.AddComponent<Canvas>();
                canvas.renderMode=RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder=31000;
                root.gameObject.AddComponent<GraphicRaycaster>();
                var main=Node(root,"主界面");
                main.Stretch();
                main.gameObject.AddComponent<StudioRaycastFilter>();
                baseGroup=main.gameObject.AddComponent<CanvasGroup>();
                home=Node(main,"启动页");
                home.Stretch();
                landscape=Node(home,"山河").gameObject.AddComponent<RawImage>();
                landscape.raycastTarget=false;
                landscape.rectTransform.Stretch();
                shade=Surface(home,"墨色",new Color(.013f,.048f,.084f,.96f));
                shade.fade=true;
                seal=Surface(home,"印",new Color32(172,56,39,255),4,true);
                Caption(seal.transform,"舆图",18,Paper,TextAnchor.MiddleCenter,true).rectTransform.Stretch();
                series=Caption(home,SeriesTitle,22,Gold,script:true);
                flourish=Surface(home,"金线",Gold);
                title=Caption(home,"地图编辑器",62,Paper,script:true);
                open=new ActionButton(home,"打开地图",StudioIcon.Folder,e.OpenMapDialog,19);
                open.Paint(Gold,Ink);
                create=new ActionButton(home,"新建地图",StudioIcon.Add,windows.ShowNewMapWindow,17);
                scenario=new ActionButton(home,"从剧本打开",StudioIcon.Book,()=>e.OpenScenarioDialog(true),17);
                settings=new ActionButton(home,"编辑器设置",StudioIcon.Settings,windows.ShowSettingsWindow);
                back=new ActionButton(home,"返回主菜单",StudioIcon.Back,e.ExitWorkspace);
                settings.Paint(new Color(.05f,.1f,.14f,.7f),Paper);
                back.Paint(new Color(.05f,.1f,.14f,.7f),Paper);

                workspace=Node(main,"地图工作区");
                workspace.Stretch();
                overlay=Node(workspace,"地图标记").gameObject.AddComponent<StudioOverlay>();
                overlay.rectTransform.Stretch();
                overlay.raycastTarget=false;
                header=Surface(workspace,"文档",Ink,hit:true);
                var bar=header.rectTransform;
                badge=Icon(bar,StudioIcon.Map,Gold);
                brand=Caption(bar,"地图工坊",22,Paper,script:true);
                badgeLine=Surface(bar,"分隔",StudioUI.Line);
                commands[0]=new ActionButton(bar,"文件",StudioIcon.Folder,()=>e.ToggleDrawer(Drawer.File));
                commands[1]=new ActionButton(bar,"视图",StudioIcon.Eye,()=>e.ToggleDrawer(Drawer.View));
                commands[2]=new ActionButton(bar,"撤销",StudioIcon.Undo,e.Undo);
                commands[3]=new ActionButton(bar,"重做",StudioIcon.Redo,e.Redo);
                commands[4]=new ActionButton(bar,"属性",StudioIcon.Sliders,()=>e.ToggleDrawer(Drawer.Properties));
                commands[5]=new ActionButton(bar,"保存",StudioIcon.Save,e.Save);
                documentLabel=Caption(bar,"",15,Muted);
                rail=Surface(workspace,"地图工具",PanelColor,10,true,true);
                for(int i=0;i<tools.Length;i++)
                {
                    var tool=(Tool)i;
                    tools[i]=new ActionButton(rail.transform,ToolNames[i],(StudioIcon)(i+1),()=>e.SelectTool(tool),13);
                    tools[i].face.rim=tools[i].face.shade=false;
                }
                hint=Surface(workspace,"状态",PanelColor,7,true);
                tip=Caption(hint.transform,"",14,Paper);
                tip.rectTransform.Stretch(12,0);
                resume=new ActionButton(workspace,"返回地图纠错",StudioIcon.Back,()=>e.OpenDrawer(Drawer.Correction));
                resume.Paint(Gold,Ink);
                drawer=Surface(workspace,"面板",PanelColor,10,true,true);
                var panel=drawer.rectTransform;
                heading=Caption(panel,"",20,Paper);
                heading.fontStyle=FontStyle.Bold;
                symbol=Icon(panel,StudioIcon.Mountain,Gold);
                hide=new ActionButton(panel,"",StudioIcon.Close,()=>e.OpenDrawer(Drawer.None));
                pageUp=new ActionButton(panel,"上翻",StudioIcon.None,()=>Panel.Page(-1));
                pageDown=new ActionButton(panel,"下翻",StudioIcon.None,()=>Panel.Page(1));
                Panel=new StudioForm(panel,e.BindDrawer,()=>!Blocked && e.IsMapReady && e.drawer==currentDrawer && e.tool==currentTool);

                veil=Surface(root,"遮罩",new Color(.015f,.038f,.055f,.72f),hit:true).rectTransform;
                veil.Stretch();
                dialog=Surface(veil,"窗口",PanelColor,12,true,true);
                dialogTitle=Caption(dialog.transform,"",21,Gold);
                dialogTitle.fontStyle=FontStyle.Bold;
                close=new ActionButton(dialog.transform,"",StudioIcon.Close,Cancel);
                modal=new StudioForm(dialog.transform,BindDialog,()=>Blocked && Key==lastKey);
                toast=Surface(root,"消息",Ink,8,true);
                message=Caption(toast.transform,"",15,Gold,TextAnchor.MiddleCenter);
                message.rectTransform.Stretch(12,2);
            }

            static Color PanelColor => StudioUI.Panel;
            bool Blocked => windows.IsModalOpen || editor.Confirming;
            int Key => windows.IsModalOpen ? windows.ScreenKey : editor.Confirming ? 200+(int)editor.drawer : 0;
            static void Show(Component part,bool visible)
            {
                if(part.gameObject.activeSelf!=visible) part.gameObject.SetActive(visible);
            }

            internal void DocumentChanged()
            {
                Panel.Reset();
                Panel.ReleaseImages();
                ReleaseLandscape();
            }

            void ReleaseLandscape()
            {
                var tex=landscape.texture;
                if(!tex) return;
                landscape.texture=null;
                Resources.UnloadAsset(tex);
            }

            internal void Dispose()
            {
                if(root) ReleaseLandscape();
            }

            void Cancel()
            {
                if(windows.IsModalOpen) windows.CloseAll();
                else editor.OpenDrawer(Drawer.None);
            }

            void BindDialog()
            {
                if(windows.IsModalOpen) windows.Bind(modal,dialogHeight);
                else if(editor.Confirming)
                {
                    bool exit=editor.drawer==Drawer.Exit;
                    modal.Label(exit ? "未保存的更改将丢失。" : "清空后将无法再撤销之前的操作。");
                    modal.Footer();
                    modal.BeginRow();
                    if(modal.Button("继续编辑",primary:true)) Cancel();
                    if(modal.Button(exit ? "离开" : "清空"))
                    {
                        if(exit) editor.ExitWorkspace();
                        else { editor.undoRedoManager.ClearHistory(); Cancel(); }
                    }
                    modal.EndRow();
                }
            }

            void PlaceHome()
            {
                var b=layout.Bounds;
                var tex=landscape.texture;
                float aspect=pixelsX/(float)pixelsY, imageAspect=tex.width/(float)tex.height;
                float u=Mathf.Min(1,aspect/imageAspect), v=Mathf.Min(1,imageAspect/aspect);
                landscape.uvRect=new Box((1-u)*.85f,(1-v)*.42f,u,v);
                bool portrait=b.width<670, shortView=b.height<500;
                float w=Mathf.Min(396,b.width-48);
                float x=portrait ? b.center.x-w/2 : b.x+Mathf.Max(38,b.width*.094f);
                float y=b.center.y-(shortView?147:200);
                shade.rectTransform.Place(new Box(0,0,portrait?pixelsX/layout.Scale*1.9f:Mathf.Min(pixelsX/layout.Scale*1.3f,x+w+540),pixelsY/layout.Scale));
                seal.rectTransform.Place(new Box(x,y+1,49,26));
                series.rectTransform.Place(new Box(x+63,y,127,30));
                flourish.rectTransform.Place(new Box(x+191,y+14,Mathf.Max(0,w-191),1));
                title.fontSize=shortView ? 48 : 62;
                title.rectTransform.Place(new Box(x-4,y+(shortView?31:44),w+10,shortView?65:86));
                float split=(w-10)*.5f;
                y+=shortView?109:167;
                open.Set(new Box(x,y,w,shortView?50:59));
                y+=shortView?59:71;
                create.Set(new Box(x,y,split,50));
                scenario.Set(new Box(x+split+10,y,split,50));
                y+=shortView?71:97;
                settings.Set(new Box(x,y,split,44));
                back.Set(new Box(x+split+10,y,split,44));
            }

            void Arrange()
            {
                var bar=layout.Header;
                header.rectTransform.Place(bar);
                bool wide=bar.width>=930, small=bar.width<680;
                Show(brand,wide);
                Show(badge,wide);
                Show(badgeLine,wide);
                badge.rectTransform.Place(new Box(17,13,28,28));
                brand.rectTransform.Place(new Box(54,0,96,54));
                badgeLine.rectTransform.Place(new Box(158,14,1,26));
                float gap=small?4:7, start=wide?174:6;
                float w=small?(bar.width-12-5*gap)/6:85;
                float end=bar.width-6-4*w-3*gap;
                for(int i=0;i<commands.Length;i++)
                {
                    var b=commands[i];
                    bool textOnly=w<76;
                    Show(b.glyph,!textOnly);
                    b.Rect.Place(new Box(i<2?start+(w+gap)*i:end+(w+gap)*(i-2),5,w,44));
                    if(textOnly)
                    {
                        b.label.rectTransform.Stretch(2,1);
                        b.label.alignment=TextAnchor.MiddleCenter;
                    }
                    else b.Set(new Box(b.Rect.anchoredPosition.x,5,w,44));
                }
                float docX=start+2*w+gap+20;
                Show(documentLabel,!small);
                documentLabel.rectTransform.Place(new Box(docX,0,Mathf.Max(0,end-docX-8),54));
                documentLabel.resizeTextForBestFit=true;
                documentLabel.resizeTextMinSize=12;
                documentLabel.resizeTextMaxSize=15;
                var strip=layout.Tools;
                rail.rectTransform.Place(strip);
                for(int i=0;i<tools.Length;i++)
                {
                    Box cell=layout.ToolButton(i);
                    cell.position-=strip.position;
                    tools[i].Set(cell,true);
                }
                drawer.rectTransform.Place(layout.Panel);
                float width=layout.Panel.width;
                symbol.rectTransform.Place(new Box(15,16,24,24));
                heading.rectTransform.Place(new Box(49,0,width-(TouchMode?225:112),55));
                hide.Set(new Box(width-52,6,44,44));
                Show(pageUp.Rect,TouchMode);
                Show(pageDown.Rect,TouchMode);
                pageUp.Set(new Box(width-170,6,54,44));
                pageDown.Set(new Box(width-111,6,54,44));
                Panel.Resize(new Box(14,59,width-28,layout.Panel.height-70));
                hint.rectTransform.Place(layout.Status);
                resume.Set(CorrectionBar(layout));
            }

            internal void Sync(MapWorkspaceLayout next)
            {
                var e=editor;
                bool resize=pixelsX!=Screen.width || pixelsY!=Screen.height || layout.Bounds!=next.Bounds ||
                    layout.Scale!=next.Scale || layout.Panel!=next.Panel || ready!=e.IsMapReady;
                if(resize)
                {
                    pixelsX=Screen.width;
                    pixelsY=Screen.height;
                    layout=next;
                    canvas.scaleFactor=layout.Scale;
                    ready=e.IsMapReady;
                    Show(home,!ready);
                    Show(workspace,ready);
                    if(ready) Arrange();
                    else
                    {
                        if(!landscape.texture) landscape.texture=Resources.Load<Texture2D>("MapStudioLandscape");
                        PlaceHome();
                    }
                }
                if(ready)
                {
                    SyncTools(resize);
                    overlay.Begin();
                    if(!Blocked)
                    {
                        if(e.tool==Tool.Model) e.model_brush.DrawSelectionHud(overlay);
                        if(e.tool==Tool.Sky) e.skyBrush.DrawOverlay(overlay);
                        if(e.tool==Tool.Effect) e.effectBrush.DrawOverlay(e.sceneCamera,layout,overlay);
                        if(e.inspectingFault) e.DrawCorrectionMarker(layout,overlay);
                    }
                    overlay.End();
                }
                if(lastKey!=Key || resize)
                {
                    lastKey=Key;
                    Show(veil,Blocked);
                    if(!Blocked) Panel.Dirty=true;
                    baseGroup.interactable=baseGroup.blocksRaycasts=!Blocked;
                    if(Blocked)
                    {
                        var b=layout.Center(windows.IsModalOpen ? 560 : 420,windows.IsModalOpen?windows.Height:208);
                        dialogHeight=b.height;
                        dialog.rectTransform.Place(b);
                        dialogTitle.text=windows.IsModalOpen? windows.Title : e.drawer==Drawer.Exit?"返回主菜单？":"清空历史记录？";
                        dialogTitle.rectTransform.Place(new Box(21,2,b.width-90,57));
                        close.Set(new Box(b.width-54,8,44,44));
                        modal.Resize(new Box(20,63,b.width-40,b.height-78));
                        modal.Reset();
                    }
                }
                if(Blocked && modal.Dirty) modal.Refresh();
                string notification=e.terrain_brush.ReadingScreen?null:e.autoSave.Notification;
                Show(toast,!string.IsNullOrEmpty(notification));
                if(!string.IsNullOrEmpty(notification) && (resize || notification!=message.text))
                {
                    message.text=notification;
                    float w=Mathf.Min(layout.Bounds.width-22,Mathf.Max(240,message.preferredWidth+44));
                    toast.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal,w);
                    float h=Mathf.Clamp(message.preferredHeight+20,46,110);
                    toast.rectTransform.Place(new Box(layout.Bounds.center.x-w/2,layout.Status.yMax-h-8,w,h));
                }
            }

            void SyncTools(bool resize)
            {
                var e=editor;
                bool changed=resize || currentTool!=e.tool || currentDrawer!=e.drawer;
                currentTool=e.tool;
                currentDrawer=e.drawer;
                bool properties=currentDrawer==Drawer.Properties;
                bool show=currentDrawer!=Drawer.None && !e.Confirming;
                Show(drawer,show);
                if(changed)
                {
                    for(int i=0;i<tools.Length;i++)
                    {
                        bool selected=(int)e.tool==i;
                        tools[i].Paint(selected?Gold:Color.clear,selected?Ink:Muted);
                    }
                    heading.text=currentDrawer==Drawer.Correction?"地图纠错":currentDrawer==Drawer.File?"地图与剧本":
                        currentDrawer==Drawer.Scenario?"关联剧本":currentDrawer==Drawer.View?"视图与显示":ToolNames[(int)e.tool];
                    symbol.icon=currentDrawer==Drawer.File?StudioIcon.Folder:currentDrawer==Drawer.View?StudioIcon.Eye:
                        currentDrawer==Drawer.Scenario?StudioIcon.Book:currentDrawer==Drawer.Correction?StudioIcon.Compass:(StudioIcon)((int)e.tool+1);
                    symbol.SetVerticesDirty();
                    commands[0].Paint(currentDrawer==Drawer.File?Selected:Control,Paper);
                    commands[1].Paint(currentDrawer==Drawer.View?Selected:Control,Paper);
                    commands[4].Paint(properties?Selected:Control,properties?Jade:Paper);
                    commands[4].label.text=properties?"收起":"属性";
                    if(!show) Panel.ReleaseImages();
                }
                commands[2].Paint(Control,Paper,e.undoRedoManager.CanUndo);
                commands[3].Paint(Control,Paper,e.undoRedoManager.CanRedo);
                if(e.lastPath!=e.lastSavedPath || e.document==null || e.wasDirty!=e.autoSave.IsDirty || resize)
                {
                    e.lastPath=e.lastSavedPath;
                    e.wasDirty=e.autoSave.IsDirty;
                    string name=string.IsNullOrEmpty(e.lastPath)?e.map.WorkContent:System.IO.Path.GetFileNameWithoutExtension(e.lastPath);
                    e.document=name+"    /    "+e.map.mapWidth+" × "+e.map.mapHeight;
                    documentLabel.text=e.document;
                    commands[5].Paint(Gold,Ink);
                    commands[5].label.text=e.wasDirty?"保存*":"保存";
                }

                bool idle=currentDrawer==Drawer.None && !e.terrain_brush.ReadingScreen;
                Show(hint,idle && !e.inspectingFault);
                Show(resume.Rect,idle && e.inspectingFault);
                if(idle && e.inspectingFault) resume.label.text=e.markerCaption;
                if(idle && !e.inspectingFault)
                {
                    if (e.status==null || e.lastColumn!=SelectedCoord.col || e.lastRow!=SelectedCoord.row || e.lastTool!=(int)e.tool)
                    {
                        e.lastColumn=SelectedCoord.col;
                        e.lastRow=SelectedCoord.row;
                        e.lastTool=(int)e.tool;
                        e.status=$"{e.lastColumn}, {e.lastRow}    "+(e.tool==Tool.Pan&&!TouchMode
                            ?"中键平移 · 滚轮缩放 · 右键旋转":ToolTips[e.lastTool]);
                    }
                    tip.text=e.SamplingArmed ? (TouchMode?"松开取样 · 双指取消":"松开鼠标取样")
                        : e.tool==Tool.Effect ? e.effectBrush.Hint : e.tool==Tool.Model ? e.model_brush.Hint : e.status;
                }
                // Brush samples, scene selections and asynchronous imports can change outside uGUI.
                bool live=properties || currentDrawer==Drawer.Correction || currentDrawer==Drawer.View;
                if(show && !Blocked && (changed || Panel.Dirty || live && (e.PointerPressed || Time.unscaledTime>=poll)))
                {
                    poll=Time.unscaledTime+(properties && e.tool==Tool.Sky ? .1f : .25f);
                    Panel.Refresh();
                }
            }
        }
    }
}
