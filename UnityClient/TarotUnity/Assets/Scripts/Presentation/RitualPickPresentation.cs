using System.Collections;
using System.Collections.Generic;
using TarotUnity.Gameplay;
using TarotUnity.UI;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TarotUnity.Presentation
{
    /// <summary>Opt-in projection of the actual fan and deck cards; never owns a draw or a reading.</summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(1150)]
    public sealed class RitualPickPresentation : MonoBehaviour
    {
        internal enum FinishStage { Fan, Flying, Selected }
        private sealed class FanInk
        {
            public RitualPaperSurface Surface;
            public float HoverAmount;
            public float PartAmount;
            public FinishStage Stage;
            public bool InTransit;
            public float LastAmount = -1f;
            public float LastPart = -99f;
            public int LastLayoutVersion = -1;
            public bool Enforced;
        }
        private readonly Dictionary<CardView, FanInk> ink = new();
        private readonly List<Transform> slots = new();
        private readonly List<RitualPickGuideGraphic> guides = new();
        private readonly List<RitualPickGuideGraphic> ticks = new();
        private readonly List<TMP_Text> labels = new();
        private readonly Dictionary<CardView, float> landed = new();
        private SpreadFanController fan;
        private DeckController deck;
        private PickedCardStaging staging;
        private ReadingFlowController flow;
        private CameraChoreographyController choreography;
        private Camera cameraView;
        private RectTransform canvas;
        private TMP_Text progress;
        private Transform world;
        private GameObject uiRoot;
        private RitualPickFrame frame;
        private Vector2Int size;
        private Vector3 lastCamPos;
        private Quaternion lastCamRot;
        private float lastCamFov;
        private int layoutVersion;
        private int lastUiLayoutVersion = -1;
        private int lastUiAccepted = -1;
        private int lastUiCount = -1;
        private readonly HashSet<CardView> landedSettled = new();
        private int count, accepted;
        private bool frozen;
        private bool movingToDraw;

        public static RitualPickPresentation Attach(GameObject host, SpreadFanController fan, DeckController deck,
            PickedCardStaging staging, ReadingFlowController flow, CameraChoreographyController choreography, Camera camera)
        {
            if (host.transform is not RectTransform || fan == null || deck == null || staging == null || camera == null) return null;
            var owner = host.AddComponent<RitualPickPresentation>();
            owner.fan=fan; owner.deck=deck; owner.staging=staging; owner.flow=flow;
            owner.choreography=choreography; owner.cameraView=camera; owner.canvas=(RectTransform)host.transform;
            owner.progress=host.transform.Find("RitualProgress")?.GetComponent<TMP_Text>();
            fan.PickPresentation=owner;
            fan.CardPicked+=owner.Picked;
            deck.CardDealt+=owner.Landed;
            staging.TransferStarted+=owner.Freeze;
            return owner;
        }

        public void Prepare(int cardCount)
        {
            ClearUi();
            count=cardCount; accepted=0; frozen=false; movingToDraw=true; frame=null;
            lastUiLayoutVersion = lastUiAccepted = lastUiCount = -1;
            ink.Clear(); landed.Clear(); landedSettled.Clear(); slots.Clear();
            EnsureWorld();
            staging.Prepare(count,cameraView);
            uiRoot=new GameObject("RitualPickGuides",typeof(RectTransform));
            uiRoot.transform.SetParent(canvas,false);
            for(var i=0;i<count;i++)
            {
                var slot=staging.Slot(i);
                slot.gameObject.AddComponent<RitualPickSlot>().Initialize(this,i);
                slots.Add(slot);
                guides.Add(Graphic("PickedGuide_"+i,false));
                ticks.Add(Graphic("PickedTick_"+i,true));
                var node=new GameObject("PickedOrder_"+i,typeof(RectTransform),typeof(TextMeshProUGUI));
                node.transform.SetParent(uiRoot.transform,false);
                var label=node.GetComponent<TMP_Text>();
                label.font=progress != null ? progress.font : null;
                label.text=(i+1).ToString(); label.alignment=TextAlignmentOptions.Center;
                label.enableAutoSizing=false; label.textWrappingMode=TextWrappingModes.NoWrap;
                label.raycastTarget=false; label.margin=Vector4.zero;
                labels.Add(label);
            }
            RitualTypography.ApplyHierarchy(uiRoot.transform);
            RefreshLayout();
        }

        private RitualPickGuideGraphic Graphic(string name,bool tick)
        {
            var node=new GameObject(name,typeof(RectTransform),typeof(RitualPickGuideGraphic));
            node.transform.SetParent(uiRoot.transform,false);
            var graphic=node.GetComponent<RitualPickGuideGraphic>();graphic.Tick=tick;graphic.raycastTarget=false;
            return graphic;
        }

        private void EnsureWorld()
        {
            if (world != null) return;
            world = new GameObject("RitualPickWorld", typeof(RitualSpreadCardLease)).transform;
            world.GetComponent<RitualSpreadCardLease>().enabled = false;
            SceneManager.MoveGameObjectToScene(world.gameObject, gameObject.scene);
        }

        /// <summary>
        /// Pre-attaches paper surface, disables unused 3D flight trails, sizes collider, and pre-builds
        /// the finish mesh while the card is active-but-hidden during the 5.8s shuffle so Spread/Gather
        /// never call SetActive, new Mesh, or Destroy mid-animation.
        /// </summary>
        public void PrewarmFanCard(CardView card, int index)
        {
            if (card == null) return;
            EnsureWorld();
            if (card.transform.parent != world) card.transform.SetParent(world, true);
            var trail = card.GetComponentInChildren<TrailRenderer>(true);
            if (trail != null)
            {
                trail.emitting = false;
                trail.enabled = false;
            }
            var paper = RitualPaperSurface.Attach(card);
            if (paper.Back != null)
            {
                paper.Back.sortingOrder = index;
                paper.Back.enabled = false;
            }
            var box = card.GetComponent<BoxCollider>();
            if (box != null)
            {
                box.center = Vector3.zero;
                box.size = new Vector3(RitualPaperSurface.PaperWidth, 0.0001f, 1f);
                box.enabled = false;
            }
            RitualPaperFinish.AttachPick(card, cameraView, flow, this);
        }

        public void PrepareFanCard(CardView card, int index) => PrepareFanCard(card, index, false);

        public void PrepareFanCard(CardView card, int index, bool inTransit)
        {
            EnsureWorld();
            if (card.transform.parent != world) card.transform.SetParent(world, true);
            var trail = card.GetComponentInChildren<TrailRenderer>(true);
            if (trail != null)
            {
                trail.emitting = false;
                trail.enabled = false;
            }
            var paper = RitualPaperSurface.Attach(card);
            if (paper.Back != null)
            {
                paper.Back.sortingOrder = index;
                paper.Back.color = Color.white;
                paper.Back.enabled = !inTransit;
            }
            ink[card] = new FanInk { Surface = paper, InTransit = inTransit };
            var box = card.GetComponent<BoxCollider>();
            if (box != null) { box.center = Vector3.zero; box.size = new Vector3(RitualPaperSurface.PaperWidth, 0.0001f, 1f); }
            SetPose(card, frame.Fan[index], Depth(index));
            RitualPaperFinish.AttachPick(card, cameraView, flow, this);
        }

        public SpriteRenderer GetFanCardBack(CardView card)
        {
            return card != null && ink.TryGetValue(card, out var value) && value.Surface != null
                ? value.Surface.Back
                : null;
        }

        /// <summary>
        /// Pauses perimeter/shadow mesh rebuilds while a fan card is rapidly flying during 1->78 Spread
        /// or 78->1 Gather, preventing 78 dynamic mesh uploads per frame.
        /// </summary>
        public void SetFanCardInTransit(CardView card, bool inTransit)
        {
            if (card != null && ink.TryGetValue(card, out var value))
            {
                value.InTransit = inTransit;
            }
        }

        public Quaternion SpreadOriginRotation()
        {
            var axes = cameraView != null ? cameraView.transform : transform;
            return axes.rotation * Quaternion.Euler(-110f, 0f, 0f);
        }

        public Vector3 SpreadOriginScale(Vector3 fanScale) => fanScale * 1.62f;

        private static float Depth(int index) => 2.5f - index * 0.0004f;

        public void FanPose(int index,out Vector3 position,out Quaternion rotation)
        {
            Projection(frame.Fan[index],Depth(index),out position,out rotation,out _);
        }

        public bool ApplyFanHover(CardView card, int index, int hoveredIndex, int hoveredRow, int hoveredInRow, float dt, BoxCollider box = null)
        {
            if (!ink.TryGetValue(card, out var value)) return false;

            var targetHover = index == hoveredIndex ? 1f : 0f;
            var targetPart = 0f;
            var row = index / 39;
            var inRow = index % 39;
            if (hoveredIndex >= 0 && row == hoveredRow && index != hoveredIndex)
            {
                var delta = inRow - hoveredInRow;
                var dist = Mathf.Abs(delta);
                if (dist <= 3)
                {
                    var weight = dist == 1 ? 1f : dist == 2 ? 0.52f : 0.2f;
                    // Right neighbours physically overlap on top of the hovered card, so part them slightly wider
                    // to reveal the hovered card's emblem cleanly without swapping sorting layers.
                    targetPart = (delta > 0 ? 1f : -0.58f) * weight;
                }
            }

            if (dt > 0f)
            {
                var hoverRate = targetHover > value.HoverAmount ? 18f : 13f;
                value.HoverAmount = Mathf.Lerp(value.HoverAmount, targetHover, 1f - Mathf.Exp(-hoverRate * dt));
                if (targetHover == 0f && value.HoverAmount < 0.0008f) value.HoverAmount = 0f;

                var partRate = Mathf.Abs(targetPart) > Mathf.Abs(value.PartAmount) ? 18f : 13f;
                value.PartAmount = Mathf.Lerp(value.PartAmount, targetPart, 1f - Mathf.Exp(-partRate * dt));
                if (targetPart == 0f && Mathf.Abs(value.PartAmount) < 0.0008f) value.PartAmount = 0f;
            }

            var hover = value.HoverAmount;
            var part = value.PartAmount;
            if (value.LastLayoutVersion == layoutVersion
                && Mathf.Approximately(value.LastAmount, hover)
                && Mathf.Approximately(value.LastPart, part)
                && value.Enforced)
            {
                return false;
            }

            var basePose = frame.Fan[index];
            var rad = basePose.Roll * Mathf.Deg2Rad;
            var outward = new Vector2(Mathf.Sin(rad), -Mathf.Cos(rad));
            var tangent = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad));
            var liftPx = (cameraView.pixelHeight - 2f * frame.Scale) * 0.056f * hover;
            var partPx = basePose.Size.x * 0.25f * part;
            var grow = 1f + 0.042f * hover;
            var pose = new RitualPickPose(basePose.Center + outward * liftPx + tangent * partPx, basePose.Size * grow, basePose.Roll);
            var depth = Depth(index);
            SetPose(card, pose, depth);

            // Keep strict monotonic deck sortingOrder (0..77) at all times so fast cursor sweeps across the fan
            // never cause two cards to share sortingOrder = 200, Z-fight, or clip/pop through neighbours on settle.
            value.Surface.Back.sortingOrder = index;
            value.Surface.Back.color = Color.white * (1f + 0.32f * hover);
            value.Surface.EnforcePaper();

            if (box != null)
            {
                if (hover <= 0f && Mathf.Approximately(part, 0f))
                {
                    box.center = Vector3.zero;
                    box.size = new Vector3(RitualPaperSurface.PaperWidth, 0.0001f, 1f);
                }
                else
                {
                    Projection(basePose, depth, out var restWorld, out _, out _);
                    box.center = card.transform.InverseTransformPoint(restWorld);
                    box.size = new Vector3(RitualPaperSurface.PaperWidth / grow, 0.0001f, 1f / grow);
                }
            }

            value.LastAmount = hover;
            value.LastPart = part;
            value.LastLayoutVersion = layoutVersion;
            value.Enforced = true;
            return true;
        }

        public IEnumerator Fly(CardView card,int index)
        {
            var from=Capture(card);
            var normalizedCenter=new Vector2(from.Center.x/cameraView.pixelWidth,from.Center.y/cameraView.pixelHeight);
            var normalizedSize=from.Size/cameraView.pixelWidth;
            var surface=RitualPaperSurface.Attach(card);
            surface.Back.sortingOrder=300; surface.Back.color=Color.white;
            if(ink.TryGetValue(card,out var value)) value.Stage=FinishStage.Flying;
            var hover=card.GetComponent<CardHoverTiltController>();
            if(hover!=null) hover.Suspend();
            for(var elapsed=0f;elapsed<RitualPickSlot.FlightSeconds;elapsed+=Time.deltaTime)
            {
                if(this==null || card==null || staging==null || staging.StagingRoot==null
                    || index>=slots.Count || slots[index]==null) yield break;
                var start=new RitualPickPose(Vector2.Scale(normalizedCenter,new Vector2(cameraView.pixelWidth,cameraView.pixelHeight)),
                    normalizedSize*cameraView.pixelWidth,from.Roll);
                var target=new RitualPickPose(frame.Slots[index].center,frame.Slots[index].size);
                SetPose(card,RitualPickLayout.Flight(start,target,elapsed/RitualPickSlot.FlightSeconds,cameraView.pixelHeight),2.48f);
                surface.EnforcePaper();
                yield return null;
            }
            if(this==null || card==null || staging==null || staging.StagingRoot==null
                || index>=slots.Count || slots[index]==null) yield break;
            SetPose(card,frame.Selected[index],2.48f);
            slots[index].GetComponent<RitualPickSlot>().ConfirmLanding(card);
            if(value!=null) value.Stage=FinishStage.Selected;
        }

        internal bool TryGetFinish(CardView card,out FinishStage stage)
        {
            stage=FinishStage.Fan;
            if(!isActiveAndEnabled || frozen || world==null || !world.gameObject.activeInHierarchy
                || fan==null || !fan.isActiveAndEnabled || flow==null || flow.State!=ReadingFlowState.Drawing
                || staging==null || staging.StagingRoot==null || card==null || !ink.TryGetValue(card,out var value)
                || value.InTransit) return false;
            stage=value.Stage;
            return true;
        }

        private RitualPickPose Capture(CardView card)
        {
            var p=cameraView.WorldToScreenPoint(card.transform.position);
            var unit=PixelUnit(2.5f,cameraView.fieldOfView);
            var right=cameraView.transform.InverseTransformDirection(card.transform.right);
            return new RitualPickPose(new Vector2(p.x,cameraView.pixelHeight-p.y),
                new Vector2(card.transform.lossyScale.x*RitualPaperSurface.PaperWidth,card.transform.lossyScale.z)/unit,
                -Mathf.Atan2(right.y,right.x)*Mathf.Rad2Deg);
        }

        private void Picked(CardView card) { accepted++; }
        private void Landed(CardView card)
        {
            if (!frozen && slots.Count > 0)
            {
                landed[card] = Time.time;
                landedSettled.Remove(card);
            }
        }
        private void Freeze() { frozen=true; if(uiRoot!=null)uiRoot.SetActive(false); }
        public void SetFanVisible(bool visible) { if(world!=null)world.gameObject.SetActive(visible); }
        public void DetachFan()
        {
            fan=null;
            if(world!=null)Destroy(world.gameObject);
            if(uiRoot!=null)uiRoot.SetActive(false);
        }
        private void LateUpdate() => RefreshLayout();

        public void RefreshLayout()
        {
            if(cameraView==null || slots.Count==0 || frozen) return;
            var active=fan!=null && fan.isActiveAndEnabled && flow!=null
                && flow.State==ReadingFlowState.Drawing && staging.StagingRoot!=null;
            if(uiRoot!=null) uiRoot.SetActive(active);
            if(!active) return;
            var viewport = new Vector2Int(cameraView.pixelWidth, cameraView.pixelHeight);
            if (viewport.x <= 2 || viewport.y <= 2) return;
            var camPos = cameraView.transform.position;
            var camRot = cameraView.transform.rotation;
            var camFov = cameraView.fieldOfView;
            if (frame == null || size != viewport || camPos != lastCamPos || camRot != lastCamRot || !Mathf.Approximately(camFov, lastCamFov))
            {
                if (frame == null || size != viewport) { size = viewport; frame = RitualPickLayout.Compute(count, size.x, size.y); }
                lastCamPos = camPos;
                lastCamRot = camRot;
                lastCamFov = camFov;
                layoutVersion++;
            }
            if (movingToDraw && (choreography == null || !choreography.IsMoving))
            {
                movingToDraw = false;
                layoutVersion++;
            }
            var uiDirty = layoutVersion != lastUiLayoutVersion || accepted != lastUiAccepted || count != lastUiCount;
            if (uiDirty)
            {
                lastUiLayoutVersion = layoutVersion;
                lastUiAccepted = accepted;
                lastUiCount = count;
                landedSettled.Clear();
            }
            for (var i = 0; i < count; i++)
            {
                if (slots[i] == null) continue;
                if (uiDirty)
                {
                    Projection(frame.Selected[i], 2.48f, out var position, out var rotation, out var scale);
                    slots[i].SetPositionAndRotation(position, rotation);
                    slots[i].localScale = scale;
                    Place(guides[i].rectTransform, frame.Slots[i]);
                    guides[i].color = new Color(180f / 255f, 150f / 255f, 90f / 255f, 37f / 255f);
                    Place(ticks[i].rectTransform, frame.Ticks[i]);
                    ticks[i].rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
                    ticks[i].Filled = i < accepted;
                    ticks[i].color = i < accepted ? new Color(222f / 255f, 195f / 255f, 140f / 255f) : new Color(161f / 255f, 131f / 255f, 83f / 255f);
                    var font = frame.LabelFont;
                    Place(labels[i].rectTransform, new Rect(frame.Labels[i] - new Vector2(frame.Slots[i].width, font * 1.5f) * 0.5f, new Vector2(frame.Slots[i].width, font * 1.5f)));
                    labels[i].fontSize = font * canvas.rect.height / size.y;
                    labels[i].color = i < accepted ? new Color(223f / 255f, 193f / 255f, 138f / 255f) : new Color(185f / 255f, 155f / 255f, 108f / 255f, 119f / 255f);
                }
                if (i >= deck.ActiveCards.Count) continue;
                var card = deck.ActiveCards[i];
                if (card == null || !landed.TryGetValue(card, out var time)) continue;
                if (!uiDirty && landedSettled.Contains(card)) continue;
                var elapsed = Time.time - time;
                var pulse = elapsed >= 0.3f ? 1f : 1f + 0.035f * (1f - RitualPickLayout.HoverEase(elapsed / 0.3f));
                SetPose(card, new RitualPickPose(frame.Selected[i].Center, frame.Selected[i].Size * pulse), 2.48f);
                ink[card].Surface.EnforcePaper();
                if (elapsed >= 0.3f) landedSettled.Add(card);
            }
            fan.RefreshPresentation();
            if (uiDirty && progress != null)
            {
                progress.text = accepted < count ? $"还可选 <size={frame.NumberFont * canvas.rect.height / size.y}><color=#F0D4A2> {count - accepted} </color></size> 张" : $"已选 <color=#F0D4A2>{count} / {count}</color>";
                progress.color = new Color(203f / 255f, 179f / 255f, 141f / 255f);
                Place(progress.rectTransform, frame.Progress);
                progress.fontSize = frame.ProgressFont * canvas.rect.height / size.y;
                progress.characterSpacing = 15f;
                var group = progress.GetComponent<CanvasGroup>(); if (group != null) group.alpha = 1f;
            }
        }

        private float PixelUnit(float depth,float fov) => depth*2f*Mathf.Tan(fov*0.5f*Mathf.Deg2Rad)/cameraView.pixelHeight;
        private void Projection(RitualPickPose pose,float depth,out Vector3 position,out Quaternion rotation,out Vector3 scale)
        {
            var axes=cameraView.transform;var fov=cameraView.fieldOfView;
            if(movingToDraw && choreography!=null) choreography.TryGetDrawPose(count,out axes,out fov);
            var unit=PixelUnit(depth,fov);
            position=axes.position+axes.rotation*new Vector3((pose.Center.x-cameraView.pixelWidth*0.5f)*unit,
                (cameraView.pixelHeight*0.5f-pose.Center.y)*unit,depth);
            rotation=axes.rotation*Quaternion.AngleAxis(-pose.Roll,Vector3.forward)*Quaternion.Euler(-90f,0f,0f);
            scale=new Vector3(pose.Size.x/RitualPaperSurface.PaperWidth,pose.Size.x/RitualPaperSurface.PaperWidth,pose.Size.y)*unit;
        }
        private void SetPose(CardView card,RitualPickPose pose,float depth)
        {
            Projection(pose,depth,out var p,out var r,out var scale);
            card.transform.SetPositionAndRotation(p,r);
            var parent=card.transform.parent!=null?card.transform.parent.lossyScale:Vector3.one;
            card.transform.localScale=new Vector3(scale.x/parent.x,scale.y/parent.y,scale.z/parent.z);
        }
        private void Place(RectTransform rect,Rect pixels)
        {
            rect.anchorMin=rect.anchorMax=rect.pivot=Vector2.one*0.5f;
            rect.anchoredPosition=new Vector2((pixels.center.x/size.x-0.5f)*canvas.rect.width,(0.5f-pixels.center.y/size.y)*canvas.rect.height);
            rect.sizeDelta=new Vector2(pixels.width/size.x*canvas.rect.width,pixels.height/size.y*canvas.rect.height);
        }
        private void ClearUi()
        {
            if(uiRoot!=null) { uiRoot.SetActive(false); Destroy(uiRoot); }
            guides.Clear();ticks.Clear();labels.Clear();
        }
        private void OnDestroy()
        {
            if(fan!=null) { fan.CardPicked-=Picked; if(fan.PickPresentation==this)fan.PickPresentation=null; }
            if(deck!=null)deck.CardDealt-=Landed;
            if(staging!=null)staging.TransferStarted-=Freeze;
            ClearUi();
            if(world!=null)
            {
                if(world.GetComponentInChildren<CardView>(true)!=null)world.GetComponent<RitualSpreadCardLease>().enabled=true;
                else Destroy(world.gameObject);
            }
        }
    }
}
