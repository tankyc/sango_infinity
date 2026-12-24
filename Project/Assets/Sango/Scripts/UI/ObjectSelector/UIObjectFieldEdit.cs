using Sango.Core;
using Sango.Core.Player;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
namespace Sango.UI
{
    public class UIObjectFieldEdit : MonoBehaviour
    {
        public UIObjectDisplayPlane uIObjectDisplayPlane;
        float clickTime = 0;
        UITextItem lastCell;
        SangoObject lastObject;
        ObjectSortTitle lastField;
        List<SangoObject> multObjets = new List<SangoObject>();
        void OnDisable() => ClearClick();
        void ClearClick()
        {
            clickTime = 0;
            lastCell = null;
            lastObject = null;
            lastField = null;
        }

        internal bool IsEditClick(UITextItem textItem, float now)
        {
            bool touch = uIObjectDisplayPlane && uIObjectDisplayPlane.TouchScrolling;
            if (clickTime > 0 && now - clickTime < (touch ? .4f : .3f) &&
                (!touch || (lastCell == textItem && ReferenceEquals(lastObject, textItem.obj)
                            && lastField == textItem.objectSortTitle)))
            {
                ClearClick();
                return true;
            }
            if (touch)
            {
                lastCell = textItem;
                lastObject = textItem.obj;
                lastField = textItem.objectSortTitle;
            }
            clickTime = now;
            return false;
        }

        public void OnSelectObjectField(UITextItem textItem)
        {
            if (IsEditClick(textItem, Time.realtimeSinceStartup))
            {
                if(textItem.gameObject.name == "idItem" || textItem.gameObject.name == "textItem")
                {
                    if(textItem.obj != null )
                    {
                        if(textItem.obj is Person)
                        {
                            Window.Instance.Open("window_create_person", textItem.obj, (System.Action)uIObjectDisplayPlane.OnRefresh);
                        }
                    }
                }
                else
                {
                    if (textItem.obj != null)
                    {
                        multObjets.Clear();
                        uIObjectDisplayPlane.GetSelectObjects(multObjets);
                        multObjets.Remove(textItem.obj);
                        multObjets.Add(textItem.obj);
                        //Sango.Log.Error(objectSortTitle.GetValueStr(obj));
                        UIDataEdit.Show(multObjets, textItem.objectSortTitle, Scenario.Cur, () =>
                        {
                            uIObjectDisplayPlane.OnRefresh();
                        });
                    }
                    else
                    {
                        Sango.Log.Error(textItem.objectSortTitle.name);
                    }
                }
            }
        }
    }
}
