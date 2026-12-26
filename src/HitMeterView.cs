using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace NowOverlayer
{
    // 입력 계기판 (hit error meter): a second copy of the game's own meter, made from the game's prefab
    // (RDConstants.errorMeterPrefab), placed and sized like any overlay item. It works even when the game's
    // meter is off in the game settings: hits are fed from scrController.UpdateHitErrorMeter (Patches.HitMeter).
    public class HitMeterView : ElementView
    {
        public static readonly List<HitMeterView> Live = new List<HitMeterView>();
        private static int _seq;

        private scrHitErrorMeter _meter;
        private RectTransform _wrapper;
        private int _shape = -1;
        private bool _failed;

        private static readonly FieldInfo TweenId = AccessTools.Field(typeof(scrHitErrorMeter), "TWEEN_ID");
        private static readonly FieldInfo Wrapper = AccessTools.Field(typeof(scrHitErrorMeter), "wrapperRectTransform");
        private static readonly FieldInfo TickLife = AccessTools.Field(typeof(scrHitErrorMeter), "tickLife");

        public HitMeterView(ElementConfig cfg, Transform parent)
        {
            Cfg = cfg;
            Root = NewRect("HitMeter", parent);
            Root.sizeDelta = new Vector2(400f, 120f);
            Live.Add(this);
        }

        private void Build()
        {
            if (_meter || _failed) return;
            GameObject prefab = RDConstants.data ? RDConstants.data.errorMeterPrefab : null;
            if (!prefab) return; // game data not loaded yet: try again next frame
            GameObject holder = null;
            try
            {
                // made under an inactive holder so Awake waits until the tween id is our own: the game's meter
                // kills its tweens by id on every restart, and a shared id would kill ours too (and the reverse)
                holder = new GameObject("NowHitMeterHolder");
                holder.SetActive(false);
                GameObject go = UnityEngine.Object.Instantiate(prefab, holder.transform, false);
                go.name = "NowHitMeter";
                _meter = go.GetComponent<scrHitErrorMeter>() ?? go.GetComponentInChildren<scrHitErrorMeter>(true);
                if (!_meter) throw new Exception("no scrHitErrorMeter on the prefab");
                TweenId?.SetValue(_meter, "nowoverlayer.hit_meter." + (++_seq));
                foreach (var sc in go.GetComponentsInChildren<UnityEngine.UI.CanvasScaler>(true)) UnityEngine.Object.Destroy(sc);
                foreach (var gr in go.GetComponentsInChildren<UnityEngine.UI.GraphicRaycaster>(true)) UnityEngine.Object.Destroy(gr);
                foreach (var g in go.GetComponentsInChildren<UnityEngine.UI.Graphic>(true)) g.raycastTarget = false;

                var rt = go.transform as RectTransform;
                go.transform.SetParent(Root, false);
                if (rt)
                {
                    rt.anchorMin = Vector2.zero;
                    rt.anchorMax = Vector2.one;
                    rt.offsetMin = rt.offsetMax = Vector2.zero;
                    rt.localScale = Vector3.one;
                }
                go.SetActive(true); // Awake runs here
                _wrapper = Wrapper?.GetValue(_meter) as RectTransform;
                _shape = -1;
                ApplyShape();
            }
            catch (Exception e)
            {
                _failed = true;
                Main.LogError("Hit meter copy failed", e);
                if (_meter) UnityEngine.Object.Destroy(_meter.gameObject);
                _meter = null;
            }
            finally
            {
                if (holder) UnityEngine.Object.Destroy(holder);
            }
        }

        private void ApplyShape()
        {
            if (!_meter) return;
            int shape = Mathf.Clamp(Cfg.MeterShape, 0, 1);
            if (shape != _shape)
            {
                _shape = shape;
                _meter.UpdateLayout(ErrorMeterSize.Normal, shape == 0 ? ErrorMeterShape.Curved : ErrorMeterShape.Straight);
            }
            TickLife?.SetValue(_meter, Mathf.Clamp(Cfg.MeterLife, 0.5f, 10f));
            if (_wrapper)
            {
                // the game puts its meter at the bottom of the screen at a size step; ours is placed by the item
                _wrapper.anchorMin = _wrapper.anchorMax = _wrapper.pivot = new Vector2(0.5f, 0.5f);
                _wrapper.anchoredPosition = Vector2.zero;
                _wrapper.localScale = Vector3.one;
                Vector2 size = _wrapper.rect.size;
                if (size.x > 1f && size.y > 1f) Root.sizeDelta = size;
            }
        }

        protected override void ApplyStyle() => ApplyShape();

        public override void Render(Snapshot s) { }

        public override void Tick(float dt)
        {
            if (!_meter) Build();
        }

        public override void OnLevelStart()
        {
            if (!_meter) return;
            try
            {
                _meter.Reset();
            }
            catch (Exception e)
            {
                Main.LogError("Hit meter reset failed", e);
            }
        }

        public void AddHit(float angle, HitMargin margin, float scale, scrPlanet planet, scrFloor floor)
        {
            if (!_meter || !Root.gameObject.activeInHierarchy) return;
            _meter.AddHit(angle, margin, scale, planet, floor);
        }

        public override void Dispose()
        {
            Live.Remove(this);
            if (_meter)
            {
                try
                {
                    _meter.Reset(); // kills our tweens before the objects go
                }
                catch (Exception)
                {
                }
            }
        }

        // Same numbers the game passes to its own meter (scrController.UpdateHitErrorMeter), without its
        // "meter is off" check.
        public static void Feed(scrFloor floor, scrPlayer player, scrPlanet planet)
        {
            if (Live.Count == 0 || floor == null || player == null || planet == null) return;
            if (!scrController.instance || !scrController.instance.gameworld) return;
            float angle = (float)(planet.cachedAngle - planet.targetExitAngle);
            if (floor.isCCW) angle = -angle;
            HitMargin? last = player.marginTracker?.lastAddedHitMargin;
            HitMargin margin = last ?? (HitMargin)4;
            if (player.midspinInfiniteMargin || !HitMarginHelper.IsPlayerHitMargin(margin)) return;
            bool flatAuto = RDC.auto && !RDC.useOldAuto;
            for (int i = Live.Count - 1; i >= 0; i--)
            {
                if (flatAuto) Live[i].AddHit(0f, margin, 1f, planet, floor);
                else Live[i].AddHit(angle, margin, (float)floor.marginScale, planet, floor);
            }
        }
    }
}
