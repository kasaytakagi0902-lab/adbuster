using System.Collections.Generic;
using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AdBuster
{
    public class AdBusterGame : MonoBehaviour
    {
        private const float W = 1080f, H = 1920f;
        private static readonly Color Ink = new Color(.16f, .20f, .23f);
        private static readonly Color Accent = new Color(.10f, .48f, .44f);
        private static readonly Color Paper = Color.white;
        [SerializeField] private Font regularFontAsset;
        [SerializeField] private Font boldFontAsset;
        private Canvas canvas;
        private RectTransform root, adLayer;
        private Text status, prompt;
        private Text articleKicker, articleHeading, articleLead, articleBody, articleCaption, articlePhotoPlaceholder, articleInterview, articleAfterword, articleHelpful, failureHeading;
        private Image articlePhoto;
        private GameObject titlePanel, failurePage;
        private ScrollRect articleScroll;
        private RectTransform articleContent;
        private Text[,] articleTableCells = new Text[4,2];
        private Image pageBackground;
        private Rect safeArea;
        private int stage, remaining, spawnCount;
        private AudioSource sfxSource;
        private readonly Dictionary<string,AudioClip> sfxClips=new Dictionary<string,AudioClip>();
        private GameObject clearPopup;
        private int lastTickSecond=-1;
        private bool forceFakeClear;
        private bool usedTestSkip; // テスト用Nキーを使った回は最高記録に入れない
        private float elapsed, limit;
        private bool playing, ended;
        private readonly List<Ad> ads = new List<Ad>();
        private Font regularFont, boldFont;

        private sealed class Ad
        {
            public RectTransform rect;
            public Button close;
            public Text timer;
            public int kind;
            public float readyAt, moveAt, createdAt;
            public bool duplicate;
            public bool closeShown;
            public bool skipped, roundShown;
            public float endCardAt;
            public RectTransform endCard;
            public RectTransform closeContainer, popup, videoPlayer, progressFill;
            public readonly List<RectTransform> movingShapes = new List<RectTransform>();
        }

        private void Start()
        {
            EnsureMainCamera();
            regularFont = regularFontAsset != null ? regularFontAsset : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            boldFont = boldFontAsset != null ? boldFontAsset : regularFont;
            BuildUi();
            SetupAudio();
            ShowTitle();
        }

        public void ConfigureFonts(Font regular, Font bold)
        {
            regularFontAsset = regular;
            boldFontAsset = bold;
        }

        public static Camera EnsureMainCamera()
        {
            var camera = Camera.main;
            if (camera != null) return camera;

            camera = FindFirstObjectByType<Camera>();
            if (camera != null)
            {
                camera.tag = "MainCamera";
                return camera;
            }

            var cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            cameraObject.transform.position = new Vector3(0f, 0f, -10f);
            camera = cameraObject.AddComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = 5f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.12f, .15f, .22f);
            camera.nearClipPlane = .3f;
            camera.farClipPlane = 100f;
            return camera;
        }

        private void Update()
        {
#if UNITY_EDITOR && ENABLE_INPUT_SYSTEM
            // 宣伝動画用：エディタでだけ P キーで 1080x1920 の画面写真をプロジェクト直下の Captures に保存
            var captureKb = UnityEngine.InputSystem.Keyboard.current;
            if (captureKb != null && captureKb.pKey.wasPressedThisFrame)
            {
                System.IO.Directory.CreateDirectory("Captures");
                string shot = $"Captures/shot_{System.DateTime.Now:HHmmss_fff}.png";
                ScreenCapture.CaptureScreenshot(shot);
                Debug.Log("[AdBuster] 画面写真を保存：" + shot);
            }
#endif
            if (Screen.safeArea != safeArea)
            {
                ApplySafeArea();
                Canvas.ForceUpdateCanvases();
                foreach(var ad in ads)
                {
                    if(ad.kind==7 || ad.kind==8)
                    {
                        if(ad.popup!=null) FitRectInside(ad.popup,ad.kind==7?root.rect:adLayer.rect,Vector2.zero);
                        if(ad.videoPlayer!=null && ad.popup!=null) FitRectInside(ad.videoPlayer,ad.popup.rect,Vector2.zero);
                    }
                    else FitAdInsideSafeArea(ad.rect,ad.rect.anchoredPosition);
                    if(ad.close!=null) ClampCloseToCard(ad.close.GetComponent<RectTransform>(),ad.closeContainer!=null?ad.closeContainer:ad.rect);
                }
            }
            if (ended && failureHeading != null)
            {
                failureHeading.color = Mathf.PingPong(Time.unscaledTime * 3.5f, 1f) > .5f
                    ? new Color(1f, .96f, .22f) : Color.white;
            }
            if (!playing) return;
#if UNITY_EDITOR && ENABLE_INPUT_SYSTEM
            // テスト用：エディタでだけ N キーで今のステージをクリア扱いにする（書き出したゲームには入らない）
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null && kb.fKey.wasPressedThisFrame) forceFakeClear = true; // テスト用：次のクリア画面を必ず広告にする
            if (kb != null && kb.nKey.wasPressedThisFrame)
            {
                foreach (var a in ads) if (a.rect != null) Destroy(a.rect.gameObject);
                usedTestSkip = true;
                ads.Clear(); remaining = 0; ClearStage(); return;
            }
#endif
            elapsed += Time.deltaTime;
            if (elapsed >= limit) { GameOver("時間切れ！記事は広告の彼方へ…"); return; }
            int secondsLeft = Mathf.CeilToInt(limit - elapsed);
            if (secondsLeft <= 5 && secondsLeft != lastTickSecond) { lastTickSecond = secondsLeft; PlaySfx("sfx_tick", .7f); }
            status.text = $"{StageLabel()}　　残り広告 {remaining}　　{Mathf.CeilToInt(limit - elapsed)}秒";
            foreach (var ad in ads)
            {
                UpdateSpecialAd(ad);
                if (ad.kind == 5 && ad.close != null && Time.time >= ad.moveAt)
                {
                    ad.moveAt = Time.time + .7f;
                    var p = ad.close.GetComponent<RectTransform>().anchoredPosition;
                    p.x = Random.Range(-ad.rect.sizeDelta.x * .32f, -ad.close.GetComponent<RectTransform>().sizeDelta.x * .6f);
                    p.y = -ad.close.GetComponent<RectTransform>().sizeDelta.y * .5f;
                    ad.close.GetComponent<RectTransform>().anchoredPosition = p;
                    ClampCloseToCard(ad.close.GetComponent<RectTransform>(),ad.rect);
                }
            }
        }

        private void UpdateSpecialAd(Ad ad)
        {
            if (ad.kind == 7)
            {
                // Keep the modal above any UI siblings that may be added while the stage is running.
                if (ad.rect != null) ad.rect.SetAsLastSibling();
                if (ad.popup != null)
                {
                    float t = Mathf.Clamp01((Time.unscaledTime - ad.createdAt) / .34f);
                    float pop = t < .72f ? Mathf.Lerp(.42f, 1.06f, t / .72f) : Mathf.Lerp(1.06f, 1f, (t - .72f) / .28f);
                    ad.popup.localScale = Vector3.one * pop;
                }
                if (!ad.closeShown && Time.unscaledTime >= ad.readyAt)
                {
                    Vector2[] corners = { new Vector2(.04f,.96f), new Vector2(.96f,.96f), new Vector2(.04f,.04f), new Vector2(.96f,.04f) };
                    AddClose(ad, corners[Random.Range(0,corners.Length)], "×", false, 56, true);
                    ad.closeShown = true;
                }
            }
            else if (ad.kind == 8)
            {
                if (ad.skipped)
                {
                    if (!ad.roundShown && Time.unscaledTime >= ad.endCardAt)
                    {
                        Vector2[] corners = { new Vector2(.96f,.96f), new Vector2(.04f,.96f), new Vector2(.96f,.04f) };
                        AddClose(ad, corners[Random.Range(0,corners.Length)], "×", false, 60, true);
                        ad.roundShown = true;
                    }
                    return;
                }
                float elapsedVideo = Time.unscaledTime - ad.createdAt;
                if (ad.progressFill != null)
                    ad.progressFill.anchorMax = new Vector2(Mathf.Clamp01(elapsedVideo / 5f),1f);
                if (ad.timer != null)
                    ad.timer.text = elapsedVideo < 5f ? $"広告・あと {Mathf.CeilToInt(5f-elapsedVideo)} 秒" : "広告・スキップできます";
                if (!ad.closeShown && elapsedVideo >= 5f)
                {
                    Vector2[] places = { new Vector2(.10f,.90f), new Vector2(.90f,.90f), new Vector2(.90f,.12f) };
                    Vector2 anchor = places[Random.Range(0,places.Length)];
                    var skip = AddButton(ad.rect,"Skip","スキップ ▶",32,Accent,anchor,Vector2.zero,new Vector2(220,78),()=>ShowVideoEndCard(ad),true);
                    var skipRect = skip.GetComponent<RectTransform>();
                    skipRect.anchoredPosition = new Vector2(anchor.x>.5f?-110f:110f,anchor.y>.5f?-39f:39f);
                    ClampCloseToCard(skipRect,ad.rect);
                    ad.close = skip;
                    ad.closeShown = true;
                }
                if (ad.videoPlayer != null)
                {
                    for (int i=0;i<ad.movingShapes.Count;i++)
                    {
                        float phase=Time.unscaledTime*(.8f+i*.19f)+i*2.1f;
                        var shape=ad.movingShapes[i];
                        shape.anchoredPosition=new Vector2(Mathf.Sin(phase)*ad.videoPlayer.rect.width*.29f,Mathf.Cos(phase*1.3f)*ad.videoPlayer.rect.height*.22f);
                        shape.localRotation=Quaternion.Euler(0,0,Mathf.Sin(phase)*18f);
                    }
                }
            }
            else if (ad.kind == 4)
            {
                if(ad.timer!=null && Time.unscaledTime<ad.readyAt)
                    ad.timer.text=$"広告・あと {Mathf.CeilToInt(ad.readyAt-Time.unscaledTime)} 秒";
                if(!ad.closeShown && Time.unscaledTime>=ad.readyAt)
                {
                    AddClose(ad,new Vector2(.96f,.96f),"×",false,38);
                    ad.closeShown=true;
                }
            }
        }

        private void BuildUi()
        {
            var go = new GameObject("AdBuster Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvas = go.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = go.GetComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(W, H); scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight; scaler.matchWidthOrHeight = .5f;
            root = Panel(go.transform, "Page", Paper, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            pageBackground = root.GetComponent<Image>();
            BuildSiteHeader(root);
            BuildArticlePage(root);
            adLayer = Panel(root, "Ads", new Color(0,0,0,0), Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            adLayer.GetComponent<Image>().raycastTarget = false; // 透明な層が記事のスクロールやタップを奪わないように
            ApplySafeArea();
            titlePanel = Panel(root,"TitleCard",Color.white,new Vector2(.5f,.5f),new Vector2(.5f,.5f),Vector2.zero,new Vector2(900,860)).gameObject;
            AddOutlineAndShadow(titlePanel.GetComponent<Image>());
            prompt = Label(titlePanel.transform, "Prompt", "", 40, Ink, new Vector2(.06f,.26f), new Vector2(.94f,.97f), Vector2.zero, Vector2.zero, TextAnchor.MiddleCenter,true);
            AddButton(titlePanel.transform, "Start", "ゲームスタート", 34, Accent, new Vector2(.5f,.12f), Vector2.zero, new Vector2(520,100), StartStage,true);
        }

        private void BuildSiteHeader(Transform parent)
        {
            Panel(parent,"Hud",Accent,new Vector2(0,1),new Vector2(1,1),new Vector2(0,-28),new Vector2(0,48));
            status=Label(parent,"Status","STAGE 1/5　・　広告を消して記事を読もう",26,Color.white,new Vector2(.04f,1),new Vector2(.96f,1),new Vector2(0,-28),new Vector2(-30,44),TextAnchor.MiddleCenter,true);
            Panel(parent,"BrowserBar",new Color(.96f,.97f,.97f),new Vector2(0,1),new Vector2(1,1),new Vector2(0,-83),new Vector2(0,58));
            Label(parent,"BrowserUrl","○　https://guide.maboroshi.example",26,new Color(.39f,.44f,.46f),new Vector2(.055f,1),new Vector2(.95f,1),new Vector2(0,-83),new Vector2(0,52),TextAnchor.MiddleLeft);
            Panel(parent,"SiteHeader",Paper,new Vector2(0,1),new Vector2(1,1),new Vector2(0,-165),new Vector2(0,96));
            // The RectTransform pivot is its default center, so position the icon by its center at x=56
            // to keep its left edge exactly 32 reference pixels from the screen edge.
            var logo=Panel(parent,"LogoMark",Accent,new Vector2(0,1),new Vector2(0,1),new Vector2(56,-164),new Vector2(48,48));
            Label(logo,"LogoStar","幻",26,Color.white,Vector2.zero,Vector2.one,Vector2.zero,new Vector2(-4,-4),TextAnchor.MiddleCenter,true);
            var siteName=Label(parent,"SiteName","まぼろし攻略帖",38,Ink,new Vector2(0,1),new Vector2(0,1),new Vector2(96,-150),new Vector2(500,58),TextAnchor.MiddleLeft,true);
            siteName.rectTransform.pivot=new Vector2(0f,.5f);
            siteName.alignment=TextAnchor.MiddleLeft;
            var siteTagline=Label(parent,"SiteTagline","あの冒険を、もっと深く。",26,new Color(.42f,.47f,.48f),new Vector2(0,1),new Vector2(0,1),new Vector2(96,-187),new Vector2(500,36),TextAnchor.MiddleLeft);
            siteTagline.rectTransform.pivot=new Vector2(0f,.5f);
            siteTagline.alignment=TextAnchor.MiddleLeft;
            CreateHamburger(parent,new Vector2(1,1),new Vector2(-72,-164));
            CreateSearchButton(parent,new Vector2(1,1),new Vector2(-154,-164));
            Panel(parent,"CategoryBar",new Color(.98f,.985f,.985f),new Vector2(0,1),new Vector2(1,1),new Vector2(0,-238),new Vector2(0,56));
            string[] categories={"攻略","キャラ","装備","掲示板"};
            for(int i=0;i<categories.Length;i++)
            {
                float x0=.06f+i*.225f;
                Label(parent,"Category_"+i,categories[i],30,i==0?Accent:new Color(.43f,.48f,.49f),new Vector2(x0,1),new Vector2(x0+.20f,1),new Vector2(0,-238),new Vector2(0,52),TextAnchor.MiddleCenter,true);
                if(i==0) Panel(parent,"CategoryActive",Accent,new Vector2(x0+.035f,1),new Vector2(x0+.165f,1),new Vector2(0,-265),new Vector2(0,4));
            }
            Label(parent,"Breadcrumb","トップ　›　特集　›　チラシガール取材",26,new Color(.43f,.48f,.49f),new Vector2(.05f,1),new Vector2(.95f,1),new Vector2(0,-305),new Vector2(-20,48),TextAnchor.MiddleLeft);
        }

        private void CreateHamburger(Transform parent,Vector2 anchor,Vector2 position)
        {
            var button=Panel(parent,"MenuButton",Paper,anchor,anchor,position,new Vector2(58,58));
            var b=button.gameObject.AddComponent<Button>(); b.targetGraphic=button.GetComponent<Image>(); DisableButtonTint(b); b.onClick.AddListener(()=>{});
            for(int i=0;i<3;i++) Panel(button,"Line"+i,Accent,new Vector2(.20f,.72f-i*.22f),new Vector2(.80f,.72f-i*.22f),Vector2.zero,new Vector2(-2,4));
        }

        private void CreateSearchButton(Transform parent,Vector2 anchor,Vector2 position)
        {
            var button=Panel(parent,"SearchButton",Paper,anchor,anchor,position,new Vector2(58,58));
            var b=button.gameObject.AddComponent<Button>(); b.targetGraphic=button.GetComponent<Image>(); DisableButtonTint(b); b.onClick.AddListener(()=>{});
            const int textureSize=64;
            var texture=new Texture2D(textureSize,textureSize,TextureFormat.RGBA32,false);
            texture.filterMode=FilterMode.Bilinear;
            var pixels=new Color32[textureSize*textureSize];
            Vector2 center=new Vector2(23f,41f),handleStart=new Vector2(34f,30f),handleEnd=new Vector2(51f,13f);
            for(int y=0;y<textureSize;y++)
                for(int x=0;x<textureSize;x++)
                {
                    Vector2 point=new Vector2(x+.5f,y+.5f);
                    float ring=Mathf.Abs(Vector2.Distance(point,center)-14f);
                    float handleDistance=DistanceToSegment(point,handleStart,handleEnd);
                    if(ring<=2.3f || handleDistance<=2.2f) pixels[y*textureSize+x]=new Color32(255,255,255,255);
                }
            texture.SetPixels32(pixels); texture.Apply(false,true);
            var sprite=Sprite.Create(texture,new Rect(0,0,textureSize,textureSize),new Vector2(.5f,.5f),textureSize);
            var iconObject=new GameObject("Magnifier",typeof(RectTransform),typeof(Image));
            iconObject.transform.SetParent(button,false);
            var iconRect=iconObject.GetComponent<RectTransform>(); iconRect.anchorMin=new Vector2(.5f,.5f); iconRect.anchorMax=new Vector2(.5f,.5f); iconRect.sizeDelta=new Vector2(48,48);
            var icon=iconObject.GetComponent<Image>(); icon.sprite=sprite; icon.color=Accent; icon.raycastTarget=false;
        }

        private static float DistanceToSegment(Vector2 point,Vector2 start,Vector2 end)
        {
            Vector2 segment=end-start;
            float lengthSquared=Vector2.Dot(segment,segment);
            float t=lengthSquared>0f?Mathf.Clamp01(Vector2.Dot(point-start,segment)/lengthSquared):0f;
            return Vector2.Distance(point,start+segment*t);
        }

        private void BuildArticlePage(Transform parent)
        {
            var viewport=Panel(parent,"ArticleViewport",Paper,new Vector2(.035f,.065f),new Vector2(.965f,.775f),Vector2.zero,Vector2.zero);
            viewport.gameObject.AddComponent<Mask>().showMaskGraphic=false;
            articleScroll=viewport.gameObject.AddComponent<ScrollRect>();
            articleScroll.viewport=viewport; articleScroll.horizontal=false; articleScroll.vertical=true; articleScroll.movementType=ScrollRect.MovementType.Clamped;
            articleScroll.scrollSensitivity=40f;
            var contentObject=new GameObject("ArticleContent",typeof(RectTransform));
            contentObject.transform.SetParent(viewport,false);
            articleContent=contentObject.GetComponent<RectTransform>();
            articleContent.anchorMin=new Vector2(0,1); articleContent.anchorMax=new Vector2(1,1); articleContent.pivot=new Vector2(.5f,1);
            articleContent.anchoredPosition=Vector2.zero; articleContent.sizeDelta=new Vector2(0,ArticleHeight);
            articleScroll.content=articleContent;

            articleKicker=ContentLabel("ArticleKicker","特集　／　チラシガール取材",26,20,52,TextAnchor.MiddleLeft,false,Accent);
            articleHeading=ContentLabel("ArticleHeading","",43,82,155,TextAnchor.UpperLeft,true,Ink);
            articleLead=ContentLabel("ArticleLead","",36,250,160,TextAnchor.UpperLeft,false,Ink);
            articleBody=ContentLabel("ArticleMeta","",26,430,52,TextAnchor.MiddleLeft,false,new Color(.42f,.47f,.48f));
            Panel(articleContent,"MetaDivider",new Color(.88f,.90f,.90f),new Vector2(.04f,1),new Vector2(.96f,1),new Vector2(0,-495),new Vector2(-30,2));

            // 取材写真（Resources/Interviews から読み込む。無いときは「画像準備中」を表示）
            var frame=Panel(articleContent,"PhotoFrame",new Color(.94f,.95f,.95f),new Vector2(.045f,1),new Vector2(.955f,1),new Vector2(0,-(525+345)),new Vector2(-24,690));
            articlePhotoPlaceholder=Label(frame,"PhotoPlaceholder","画像準備中",36,new Color(.55f,.6f,.61f),Vector2.zero,Vector2.one,Vector2.zero,Vector2.zero,TextAnchor.MiddleCenter,true);
            var photoObject=new GameObject("Photo",typeof(RectTransform),typeof(Image));
            photoObject.transform.SetParent(frame,false);
            var photoRect=photoObject.GetComponent<RectTransform>(); photoRect.anchorMin=Vector2.zero; photoRect.anchorMax=Vector2.one; photoRect.offsetMin=Vector2.zero; photoRect.offsetMax=Vector2.zero;
            articlePhoto=photoObject.GetComponent<Image>(); articlePhoto.preserveAspect=true; articlePhoto.raycastTarget=false;
            articleCaption=ContentLabel("PhotoCaption","",26,1222,52,TextAnchor.MiddleLeft,false,new Color(.42f,.47f,.48f));

            ContentLabel("HelpfulPrompt","この記事は役に立ちましたか？",32,1300,52,TextAnchor.MiddleLeft,true,Ink);
            ContentButton("HelpfulYes","はい、役に立った",30,Accent,.05f,.49f,1355,82,()=>articleHelpful.text="ご回答ありがとうございます！");
            ContentButton("HelpfulNo","いいえ",30,Ink,.51f,.95f,1355,82,()=>articleHelpful.text="次回の記事づくりに活かします。");
            articleHelpful=ContentLabel("HelpfulFeedback","",26,1445,38,TextAnchor.MiddleLeft,false,Accent);

            var toc=Panel(articleContent,"TableOfContents",new Color(.97f,.98f,.98f),new Vector2(.04f,1),new Vector2(.96f,1),new Vector2(0,-1650),new Vector2(-30,290));
            toc.gameObject.AddComponent<Outline>().effectColor=new Color(.88f,.91f,.91f);
            Label(toc,"TocTitle","この記事の目次",32,Ink,new Vector2(.05f,.77f),new Vector2(.95f,.96f),Vector2.zero,new Vector2(-20,-4),TextAnchor.MiddleLeft,true);
            string[] tocLabels={"１．プロフィール","２．インタビュー","３．編集後記"};
            float[] tocTargets={SectionProfileY,SectionInterviewY,SectionAfterwordY};
            for(int i=0;i<tocLabels.Length;i++)
            {
                float target=tocTargets[i];
                var link=Panel(toc,"TocLink_"+i,new Color(0,0,0,0),new Vector2(.05f,.55f-i*.21f),new Vector2(.95f,.55f-i*.21f),Vector2.zero,new Vector2(-12,48));
                var tocButton=link.gameObject.AddComponent<Button>(); tocButton.targetGraphic=link.GetComponent<Image>(); DisableButtonTint(tocButton);
                tocButton.onClick.AddListener(()=>ScrollArticleTo(target));
                Label(link,"Label",tocLabels[i]+"　›",28,Accent,Vector2.zero,Vector2.one,new Vector2(8,0),new Vector2(-16,-4),TextAnchor.MiddleLeft,true);
            }

            AddArticleSection("ProfileSection","１．プロフィール",36,SectionProfileY,70);
            BuildArticleTable();
            AddArticleSection("InterviewSection","２．インタビュー",36,SectionInterviewY,70);
            articleInterview=ContentLabel("InterviewBody","",34,SectionInterviewY+80,880,TextAnchor.UpperLeft,false,Ink);
            articleInterview.lineSpacing=1.1f;
            AddArticleSection("AfterwordSection","３．編集後記",36,SectionAfterwordY,70);
            articleAfterword=ContentLabel("AfterwordBody","",34,SectionAfterwordY+80,200,TextAnchor.UpperLeft,false,Ink);

            AddArticleSection("RelatedSection","関連記事",36,3570,70);
            string[] related={"歴代チラシガール 全員集合！","配布ロボの上手な付き合い方","卒業ライブ（転生）のおすすめタイミング"};
            for(int i=0;i<related.Length;i++)
                ContentLabel("Related_"+i,"›　"+related[i]+"　　読む →",28,3650+i*58,50,TextAnchor.MiddleLeft,false,Accent);
            Panel(articleContent,"Footer",new Color(.96f,.97f,.97f),Vector2.zero,new Vector2(1,0),new Vector2(0,105),new Vector2(0,210));
            ContentLabel("FooterInfo","運営者情報　｜　お問い合わせ　｜　広告掲載について\n© まぼろし攻略帖　掲載内容はゲーム内の架空の記事です。",26,ArticleHeight-200,165,TextAnchor.MiddleCenter,false,new Color(.42f,.47f,.48f));
            articleScroll.gameObject.SetActive(false);
        }

        private const float ArticleHeight=4100f;
        private const float SectionProfileY=1840f, SectionInterviewY=2250f, SectionAfterwordY=3240f;

        private void ScrollArticleTo(float y)
        {
            Canvas.ForceUpdateCanvases();
            float scrollable=Mathf.Max(1f,articleContent.rect.height-articleScroll.viewport.rect.height);
            articleScroll.verticalNormalizedPosition=1f-Mathf.Clamp01((y-20f)/scrollable);
        }

        private void BuildArticleTable()
        {
            string[] headers={"項目","内容"};
            float[] widths={.28f,.64f};
            float yTop=SectionProfileY+80f,rowHeight=70f;
            for(int row=0;row<4;row++)
            {
                float x=.04f;
                for(int col=0;col<2;col++)
                {
                    float next=x+widths[col];
                    var cell=Panel(articleContent,$"TableCell_{row}_{col}",row==0?new Color(.91f,.96f,.95f):(row%2==0?new Color(.975f,.98f,.98f):Color.white),new Vector2(x,1),new Vector2(next,1),new Vector2(0,-(yTop+row*rowHeight+rowHeight*.5f)),new Vector2(-4,rowHeight-4));
                    articleTableCells[row,col]=Label(cell,$"TableText_{row}_{col}",row==0?headers[col]:"",32,Ink,new Vector2(0,0),Vector2.one,new Vector2(9,0),new Vector2(-16,-4),TextAnchor.MiddleLeft,row==0||col==0);
                    cell.gameObject.AddComponent<Outline>().effectColor=new Color(.88f,.91f,.91f);
                    x=next;
                }
            }
        }

        private Text ContentLabel(string name,string value,int size,float y,float height,TextAnchor align,bool bold,Color color)
        {
            return Label(articleContent,name,value,size,color,new Vector2(.045f,1),new Vector2(.955f,1),new Vector2(0,-(y+height*.5f)),new Vector2(-24,height),align,bold);
        }

        private Text AddArticleSection(string name,string title,int size,float y,float height)
        {
            Panel(articleContent,name+"Accent",Accent,new Vector2(.045f,1),new Vector2(.052f,1),new Vector2(0,-(y+height*.5f)),new Vector2(0,height-6));
            return ContentLabel(name,title,size,y,height,TextAnchor.MiddleLeft,true,Ink);
        }

        private Button ContentButton(string name,string title,int size,Color color,float xMin,float xMax,float y,float height,UnityEngine.Events.UnityAction action)
        {
            var button=Panel(articleContent,name,new Color(.95f,.97f,.97f),new Vector2(xMin,1),new Vector2(xMax,1),new Vector2(0,-(y+height*.5f)),new Vector2(-8,height));
            button.gameObject.AddComponent<Outline>().effectColor=new Color(.88f,.91f,.91f);
            var component=button.gameObject.AddComponent<Button>(); component.targetGraphic=button.GetComponent<Image>(); DisableButtonTint(component); component.onClick.AddListener(action);
            Label(button,"Label",title,size,color,Vector2.zero,Vector2.one,new Vector2(0,0),new Vector2(-8,-8),TextAnchor.MiddleCenter,true);
            return component;
        }

        private void ApplySafeArea()
        {
            safeArea=Screen.safeArea;
            if(adLayer==null || Screen.width<=0 || Screen.height<=0) return;
            adLayer.anchorMin=new Vector2(safeArea.xMin/Screen.width,safeArea.yMin/Screen.height);
            adLayer.anchorMax=new Vector2(safeArea.xMax/Screen.width,safeArea.yMax/Screen.height);
            adLayer.offsetMin=Vector2.zero;
            adLayer.offsetMax=Vector2.zero;
        }

        // ---- チラシガール取材記事 ----
        private sealed class Interview
        {
            public string kicker, title, lead, image, caption, interview, afterword;
            public string[,] profile; // 3行×2列（項目・内容）
        }

        private static readonly Interview[] Interviews =
        {
            new Interview{
                kicker="特集　／　歴代チラシガール取材 vol.1",
                title="初代チラシガールに聞く「1日1000枚」配る極意",
                lead="すべてはここから始まった。茶色のツインテールがトレードマークの初代に、駅前ロータリーで話を聞きました。",
                image="girl_0", caption="▲ 駅前ロータリーで取材に応じてくれた初代チラシガール",
                profile=new[,]{{"名前","初代チラシガール"},{"髪と衣装","茶色の髪・ピンクのスカート"},{"持ち場","駅前ロータリー"}},
                interview="Q．1日に何枚くらい配っていますか？\nA．調子のいい日は1000枚くらいです！ タップしてもらえると、どんどん元気が出てきます。\n\nQ．受け取ってもらうコツは？\nA．急いでいる人の進む方向に、そっと差し出すこと。あとは笑顔です！\n\nQ．後輩たちにひとこと！\nA．最初は1枚ずつでいいんです。受け取ってもらえた1枚を大事にしてね。",
                afterword="取材中も通りかかった人に声をかけ続けていた初代。編集部も1枚もらいました。"
            },
            new Interview{
                kicker="特集　／　歴代チラシガール取材 vol.2",
                title="2代目は金髪で再デビュー！夕方の商店街に密着",
                lead="卒業ライブを経て、金髪と緑のスカートで生まれ変わった2代目。にぎわう夕方の商店街で密着取材しました。",
                image="girl_1", caption="▲ ちょうちんが灯る商店街で。夕方は「かき入れ時」だそう",
                profile=new[,]{{"名前","2代目チラシガール"},{"髪と衣装","金色の髪・緑のスカート"},{"持ち場","商店街"}},
                interview="Q．生まれ変わってみてどうですか？\nA．髪の色が変わって、自分でもびっくり！ でも配り方は初代から受け継いでいます。\n\nQ．配布ロボとの仲は？\nA．すごく頼りになります。たまに受け取ってない人にも押し付けちゃうので注意してます（笑）\n\nQ．商店街ならではの工夫は？\nA．お店の人に先にあいさつしておくこと。顔を覚えてもらえると配りやすいんです。",
                afterword="ロボとの息の合った配布は見事でした。次回はロボ側のインタビューも検討中です。"
            },
            new Interview{
                kicker="特集　／　歴代チラシガール取材 vol.3",
                title="クールな黒髪の3代目、大学前で学生に大人気",
                lead="落ち着いた黒髪とターコイズのスカートが目を引く3代目。持ち場の大学前で、学生たちとの交流について聞きました。",
                image="girl_2", caption="▲ 木々の多い大学前で。授業の合間がねらい目だとか",
                profile=new[,]{{"名前","3代目チラシガール"},{"髪と衣装","黒い髪・ターコイズのスカート"},{"持ち場","大学前"}},
                interview="Q．学生さんの反応はどうですか？\nA．みんな優しいです！ 「また来てるね」って声をかけてもらえるとうれしくなります。\n\nQ．配る時間で気をつけていることは？\nA．授業が終わる時間を覚えておくこと。チャイムのあとが勝負です。\n\nQ．クールに見られがちでは？\nA．よく言われます（笑） でも中身は歴代でいちばんおしゃべりかも。",
                afterword="取材のあとも学生さんとおしゃべりが止まらなかった3代目。見た目とのギャップに編集部もびっくりでした。"
            },
            new Interview{
                kicker="特集　／　歴代チラシガール取材 vol.4",
                title="読者の質問に答えます！ ピンク髪の4代目と一問一答",
                lead="ピンクの髪に青いスカートの4代目が、読者から集まった質問に答えてくれました。ヘアピンのひみつも明らかに！",
                image="girl_3", caption="▲ 質問ひとつひとつに笑顔で答えてくれた4代目",
                profile=new[,]{{"名前","4代目チラシガール"},{"髪と衣装","ピンクの髪・青いスカート"},{"お気に入り","ハートのヘアピン"}},
                interview="Q．ヘアピンのハートにはひみつがある？\nA．チラシのハートとおそろいなんです。歴代みんな同じヘアピンをつけています！\n\nQ．好きな食べ物は？\nA．配り終わったあとのクレープです。いちばんおいしいご褒美！\n\nQ．チャームポイントは？\nA．ほっぺです！ よくピンク色だねって言われます。",
                afterword="質問を送ってくださった読者のみなさん、ありがとうございました。第2弾も募集中です。"
            },
            new Interview{
                kicker="特集　／　速報",
                title="【速報】チラシガール、ついに3Dモデル化しました！",
                lead="2Dの姿でおなじみのチラシガールが、ついに3Dモデルに！ 立体になった新しい姿をお届けします。",
                image="chirashi_3d", caption="▲ 3Dモデルになったチラシガール。ツインテールもヘアピンもそのまま！",
                profile=new[,]{{"名前","チラシガール（3D）"},{"変わったところ","立体になって、どこから見てもかわいい"},{"特技","ステージでのダンス"}},
                interview="Q．3Dになった感想は？\nA．自分の後ろ姿を初めて見ました！ ツインテールってこうなってたんだ…って感動です。\n\nQ．3Dになって、できるようになったことは？\nA．ステージで踊れるようになりました！ もっと上手になったら、また見に来てください。\n\nQ．2Dの姿とどっちが好き？\nA．どっちも私です！ でも3Dのほうが、チラシを渡すときの距離が近く感じるかも。",
                afterword="2Dでも3Dでも、手にはしっかりチラシ。今後の続報は、まぼろし攻略帖でいち早くお届けします。"
            },
            new Interview{
                kicker="特集　／　歴代チラシガール取材 vol.5",
                title="水色髪の5代目、ついにステージデビュー！",
                lead="知名度を重ねてステージに立った5代目。水色の髪にラベンダーのスカートで、スポットライトを浴びながら話してくれました。",
                image="girl_4", caption="▲ ステージに立つ5代目。スポットライトがよく似合う",
                profile=new[,]{{"名前","5代目チラシガール"},{"髪と衣装","水色の髪・ラベンダーのスカート"},{"目標","アイドルとして大きな会場へ"}},
                interview="Q．ステージに立った気分は？\nA．チラシを配っていたころを思い出して、ちょっと泣きそうでした。\n\nQ．グッズも作っているとか？\nA．はい！ ペンライトやタオルも少しずつ増やしています。応援してもらえると強くなれるんです。\n\nQ．ファンのみなさんへ！\nA．チラシを受け取ってくれた人は、みんな最初のファンです。ありがとう！",
                afterword="ステージの上でも、手にはしっかりチラシ。初心を忘れない姿勢に編集部も感動しました。"
            },
            new Interview{
                kicker="特集　／　歴代チラシガール取材 vol.6",
                title="赤い髪の6代目、神社の参道で配るひみつ",
                lead="鳥居の前で赤い髪がよく映える6代目。参拝客でにぎわう神社の参道ならではの配り方を聞きました。",
                image="girl_5", caption="▲ 鳥居の前で。参道はゆっくり歩く人が多いのがポイント",
                profile=new[,]{{"名前","6代目チラシガール"},{"髪と衣装","赤い髪・淡いピンクのスカート"},{"持ち場","神社の参道"}},
                interview="Q．参道で配るときのコツは？\nA．ゆっくり歩いている人が多いので、こちらもゆっくり、ていねいに渡します。\n\nQ．お正月は大変では？\nA．人が多すぎて、チラシがすぐなくなっちゃいます。うれしい悲鳴です！\n\nQ．お願いごとは？\nA．歴代のみんなが、ずっと元気に配れますように。",
                afterword="お参りのあとに必ずチラシを受け取る常連さんもいるそう。参道の新しい名物になりそうです。"
            },
            new Interview{
                kicker="特集　／　歴代チラシガール取材 vol.7",
                title="紫の髪の7代目、夜のスタジアム前で大活躍",
                lead="試合帰りの人の波を相手に配る7代目。紫の髪とオレンジのスカートで、夜のスタジアム前に立つ理由を聞きました。",
                image="girl_6", caption="▲ ライトに照らされたスタジアム前で。試合終了直後が勝負",
                profile=new[,]{{"名前","7代目チラシガール"},{"髪と衣装","紫の髪・オレンジのスカート"},{"持ち場","スタジアム前（夜）"}},
                interview="Q．夜に配るのはこわくない？\nA．ライトが明るいし、みんな試合の話で盛り上がっているので楽しいです！\n\nQ．たくさんの人が一気に来るのでは？\nA．はい、配布ロボと手分けして、一瞬で配りきります。\n\nQ．応援しているチームは？\nA．ひみつです（笑） どっちのファンにも配りたいので！",
                afterword="勝っても負けても笑顔でチラシを受け取ってもらえる7代目。夜のスタジアムがちょっと明るく見えました。"
            },
            new Interview{
                kicker="特集　／　歴代チラシガール取材 vol.8",
                title="銀髪の8代目、野外フェス会場で最高の夏",
                lead="歴代最新の8代目は、銀色の髪に赤いスカート。音楽が鳴りひびく野外フェス会場で、今の目標を聞きました。",
                image="girl_7", caption="▲ フェスのステージを背に。会場の熱気に負けない笑顔",
                profile=new[,]{{"名前","8代目チラシガール"},{"髪と衣装","銀色の髪・赤いスカート"},{"持ち場","野外フェス会場"}},
                interview="Q．フェスで配るのはどうですか？\nA．音が大きいので、声よりも笑顔と手の動きで伝えています！\n\nQ．歴代のみなさんについてどう思う？\nA．みんなが配ってきたチラシがあったから、私もここに立てているんだと思います。\n\nQ．これからの目標は？\nA．カウントダウン広場で、新しい年の最初のチラシを配ることです！",
                afterword="歴代の思いを受け継いで、8代目は今日も会場を走り回っています。次の転生にも注目です。"
            },
        };

        private readonly Dictionary<string,Sprite> interviewSprites=new Dictionary<string,Sprite>();

        private Sprite LoadInterviewSprite(string name)
        {
            if(interviewSprites.TryGetValue(name,out var cached)) return cached;
            Sprite sprite=null;
            var texture=Resources.Load<Texture2D>("Interviews/"+name);
            if(texture!=null) sprite=Sprite.Create(texture,new Rect(0,0,texture.width,texture.height),new Vector2(.5f,.5f),100f);
            interviewSprites[name]=sprite;
            return sprite;
        }

        // 歴代8人の取材と、STAGE 5 クリア時（stage==4）に出る3Dモデル化の記事の9本を順番に出す
        private void ShowArticleForStage()
        {
            int a=stage%Interviews.Length;
            var item=Interviews[a];
            bool encore=stage>=Interviews.Length;
            articleKicker.text=item.kicker;
            articleHeading.text=encore?$"{item.title}（アンコール掲載）":item.title;
            articleLead.text=item.lead;
            articleBody.text=$"更新日：2026年12月{1+a}日　　取材・文：編集部　　約{3+a%3}分で読めます";
            var sprite=LoadInterviewSprite(item.image);
            articlePhoto.sprite=sprite;
            articlePhoto.enabled=sprite!=null;
            articlePhotoPlaceholder.gameObject.SetActive(sprite==null);
            articleCaption.text=item.caption;
            for(int row=1;row<4;row++)
                for(int col=0;col<2;col++)
                    articleTableCells[row,col].text=item.profile[row-1,col];
            articleInterview.text=item.interview;
            articleAfterword.text=item.afterword;
            articleHelpful.text="";
            articleScroll.gameObject.SetActive(true);
            Canvas.ForceUpdateCanvases();
            articleScroll.verticalNormalizedPosition=1f;
        }

        private void ShowTitle()
        {
            int best=LoadBestStage();
            string bestLine=best>0?$"\n最高記録：STAGE {best} クリア":"";
            prompt.text = "このサイトの広告を消せ！\n\n本物の「×」だけをタップして、\nチラシガールの取材記事を読もう。\n広告本体やニセの「×」には注意！\n\n全５ステージ＋エンドレス\n（制限時間あり）"+bestLine;
            if(titlePanel!=null) titlePanel.SetActive(true);
            status.text="STAGE 1/5　・　広告を消して記事を読もう";
        }

        // ---- ステージ構成 ----
        // STAGE 1〜5 は固定（チュートリアル）。STAGE 6 以降はランダム配置のエンドレス。
        private const int FixedStageCount = 5;
        private const string BestStageKey = "AdBuster.BestStage";

        private string StageLabel()
        {
            return stage < FixedStageCount ? $"STAGE {stage+1}/{FixedStageCount}" : $"STAGE {stage+1}　∞";
        }

        private static int LoadBestStage()
        {
            try { return PlayerPrefs.GetInt(BestStageKey, 0); } catch { return 0; }
        }

        private void SaveBestStage(int clearedStageNumber)
        {
            try
            {
                if (clearedStageNumber > PlayerPrefs.GetInt(BestStageKey, 0))
                {
                    PlayerPrefs.SetInt(BestStageKey, clearedStageNumber);
                    PlayerPrefs.Save();
                }
            }
            catch { }
        }

        private void StartStage()
        {
            PlaySfx("sfx_start");
            lastTickSecond=-1;
            if(stage==0) usedTestSkip=false;
            if(clearPopup!=null) { Destroy(clearPopup); clearPopup=null; }
            ClearChildren(adLayer); ads.Clear();
            if(titlePanel!=null) titlePanel.SetActive(false);
            if(articleScroll!=null) articleScroll.gameObject.SetActive(false);
            prompt.gameObject.SetActive(false); stage = Mathf.Max(stage,0); spawnCount = 0;
            int[] kinds = StageKinds(stage);
            remaining=kinds.Length;
            limit = StageTimeLimit(stage, kinds); elapsed = 0; playing = true; ended = false;
            for (int i=0;i<kinds.Length;i++) Spawn(kinds[i], i);
            status.gameObject.SetActive(true);
            status.color = Color.white;
            status.text=$"{StageLabel()}　・　広告 {remaining}　・　{Mathf.CeilToInt(limit)}秒";
        }

        private float StageTimeLimit(int s, int[] kinds)
        {
            if (s < FixedStageCount) return 46 - s * 4;
            // エンドレス：基本12秒＋広告1つにつき約4秒（ステージが進むと少しずつ短く、最低2.6秒）
            // ×が出るまで待たされる広告はその分を上乗せ（動画5秒・カウントダウン4秒・暗転2秒）
            int e = s - FixedStageCount;
            float perAd = Mathf.Max(2.6f, 4f - e * 0.1f);
            float t = 12f + kinds.Length * perAd;
            foreach (var k in kinds)
            {
                if (k == 8) t += 5f;
                else if (k == 4) t += 4f;
                else if (k == 7) t += 2f;
            }
            return Mathf.Round(t);
        }

        private int[] StageKinds(int s)
        {
            switch (s) {
                case 0: return new[]{0,1,7};
                case 1: return new[]{0,2,8};
                case 2: return new[]{1,3,4,5};
                case 3: return new[]{0,5,6,2};
                case 4: return new[]{0,1,2,3,4,5,6,8};
                default: return RandomStageKinds(s);
            }
        }

        // エンドレス用のランダム配置。
        // 0=全画面 1=下バナー 2=小さい× 3=ニセ×つき 4=カウントダウン 5=逃げる× 6=消すと増える 7=暗転して中央に出る 8=動画
        private int[] RandomStageKinds(int s)
        {
            int e = s - FixedStageCount;                    // 0,1,2...
            int count = Mathf.Min(4 + e / 2, 10);           // 4個から始まり2ステージごとに+1、最大10個
            var list = new List<int>();
            bool hasFull=false, hasBanner=false, hasModal=false, hasVideo=false;

            // 毎回なにかしら「目立つ広告」を1つ入れる
            int headline = Random.Range(0, 3); // 0:全画面 1:暗転 2:動画
            if (headline == 0) { list.Add(0); hasFull = true; }
            else if (headline == 1) { list.Add(7); hasModal = true; }
            else { list.Add(8); hasVideo = true; }

            int guard = 0;
            while (list.Count < count && guard++ < 200)
            {
                int k = Random.Range(0, 9);
                if (k == 0 && hasFull) continue;
                if (k == 1 && hasBanner) continue;
                // 暗転広告と動画広告はそれぞれ1つまで。両方同時に出るのはSTAGE 9から
                if (k == 7 && (hasModal || (hasVideo && e < 3))) continue;
                if (k == 8 && (hasVideo || (hasModal && e < 3))) continue;
                if (k == 6 && list.Contains(6) && e < 6) continue; // 増える広告の重ねがけは後半だけ
                if (k == 0) hasFull = true;
                if (k == 1) hasBanner = true;
                if (k == 7) hasModal = true;
                if (k == 8) hasVideo = true;
                list.Add(k);
            }
            // 全画面広告は他の小さな広告の下に来るよう最初に、暗転広告は最後に出す
            list.Sort((x, y) => Order(x).CompareTo(Order(y)));
            return list.ToArray();
        }

        private static int Order(int kind)
        {
            if (kind == 0) return 0;
            if (kind == 8) return 2;
            if (kind == 7) return 3;
            return 1;
        }

        private void Spawn(int kind, int index, bool bonus = false)
        {
            spawnCount++;
            Canvas.ForceUpdateCanvases();
            if(kind==7) { SpawnInterstitial(index); return; }
            if(kind==8) { SpawnVideoAd(index); return; }
            Vector2[] positions = { new Vector2(-245,300), new Vector2(245,300), new Vector2(-245,-5), new Vector2(245,-5), new Vector2(-245,-310), new Vector2(245,-310), new Vector2(0,30) };
            Vector2 size = kind == 0 ? new Vector2(960,1450) : kind == 1 ? new Vector2(980,230) : new Vector2(460,410);
            var pos = positions[index % positions.Length]; if(kind==0) pos = new Vector2(0,70);
            if(kind==1) pos.y=-690;
            Color[] colors={new Color(.13f,.18f,.29f),new Color(1f,.93f,.78f),new Color(.91f,.84f,.98f),new Color(1f,.87f,.88f),new Color(.12f,.16f,.19f),new Color(.84f,.96f,.92f),new Color(.83f,.91f,.99f)};
            Color textColor=kind==0||kind==4?Color.white:Ink;
            var rect = Panel(adLayer, "Ad_"+spawnCount, colors[Mathf.Clamp(kind,0,6)], new Vector2(.5f,.5f), new Vector2(.5f,.5f), pos, size);
            FitAdInsideSafeArea(rect,pos);
            rect.SetAsLastSibling();
            AddAdFrame(rect);
            var cardButton = rect.gameObject.AddComponent<Button>();
            cardButton.targetGraphic = rect.GetComponent<Image>();
            DisableButtonTint(cardButton);
            cardButton.onClick.AddListener(() => GameOver("広告の本体をタップしてしまった！"));
            var ad = new Ad{rect=rect,kind=kind,duplicate=bonus,createdAt=Time.unscaledTime,closeContainer=rect}; ads.Add(ad);
            BuildAdCreative(ad,index,textColor);
            var bodyWidth=Mathf.Min(300f,rect.rect.width-48f);
            var bodyHeight=Mathf.Min(76f,rect.rect.height*.32f);
            AddButton(rect,"Body",AdButtonText(kind),36,new Color(.97f,.98f,.98f),new Vector2(.5f,.05f),new Vector2(0,bodyHeight*.5f+6f),new Vector2(bodyWidth,bodyHeight),()=>GameOver("広告の中身をタップしてしまった！"),true);
            if(kind==3)
            {
                AddClose(ad,new Vector2(.76f,.96f),"×",false,38);
                AddClose(ad,new Vector2(.96f,.96f),"×",true,38);
            }
            else if(kind==4)
            {
                ad.readyAt=Time.unscaledTime+3.5f;
            }
            else AddClose(ad,new Vector2(.96f,.96f),"×",false,kind==2?24:48);
        }

        private string AdButtonText(int kind)
        {
            switch(kind)
            {
                case 0: return "ゲームを始める";
                case 1: return "セールを見る";
                case 2: return "無料で読む";
                case 3: return "診断をはじめる";
                case 4: return "動画を見る";
                case 5: return "チェックする";
                default: return "今すぐチェック";
            }
        }

        private void BuildAdCreative(Ad ad,int index,Color textColor)
        {
            int kind=ad.kind;
            string[] titles={
                "レベル99から始められる！","森の市・週末セール","夜ふかし魔導書","あなたの冒険タイプ診断",
                "新作トレーラー公開！","装備相性チェック","もう一枚？ おかわり便"
            };
            string[] details={
                "★★★★★ 4.8　伝説の剣！","最大70%OFF　残り3個！","今だけ３話無料！続きも読める","３問で診断！冒険タイプは？",
                "広告・まもなくスキップできます","装備相性を30秒で診断！","消したのに？もう一枚！"
            };
            string title=titles[Mathf.Clamp(kind,0,6)];
            string detail=details[Mathf.Clamp(kind,0,6)];
            // 小さい広告（2〜6）は上端に「広告」ラベルと×が並ぶので、タイトルをその下から始める
            bool small=kind>=2;
            float titleRight=kind==1?.66f:.94f;
            float titleTop=small?.84f:.93f;
            float titleBottom=kind==1?.64f:(kind==4?.64f:(small?.60f:.62f));
            float detailsTop=kind==1?.63f:(kind==4?.62f:(small?.58f:.58f));
            float detailsBottom=kind==1?.43f:(kind==4?.44f:(small?.32f:.36f));
            int titleSize=kind==0?40:(small?32:36);
            int detailSize=small?30:36;
            Label(ad.rect,"AdBadge","広告",26,textColor,new Vector2(.04f,.96f),new Vector2(.27f,.96f),new Vector2(0,-24),new Vector2(-8,48),TextAnchor.MiddleLeft,true);
            Label(ad.rect,"AdTitle",title,titleSize,textColor,new Vector2(.06f,titleBottom),new Vector2(titleRight,titleTop),Vector2.zero,new Vector2(-34,-8),TextAnchor.MiddleCenter,true);
            Label(ad.rect,"AdDetails",detail,detailSize,textColor,new Vector2(.06f,detailsBottom),new Vector2(.94f,detailsTop),Vector2.zero,new Vector2(-34,-6),TextAnchor.MiddleCenter);
            if(kind==1)
            {
                Panel(ad.rect,"SaleBadge",new Color(.78f,.25f,.20f),new Vector2(.68f,.70f),new Vector2(.94f,.88f),Vector2.zero,new Vector2(-10,-6));
                Label(ad.rect,"SaleBadgeText","７０％ OFF",26,Color.white,new Vector2(.68f,.70f),new Vector2(.94f,.88f),Vector2.zero,new Vector2(-10,-6),TextAnchor.MiddleCenter,true);
            }
            if(kind==4)
                ad.timer=Label(ad.rect,"Countdown","広告・あと 4 秒",30,textColor,new Vector2(.24f,.35f),new Vector2(.76f,.35f),Vector2.zero,new Vector2(-6,48),TextAnchor.MiddleCenter,true);
        }

        private void AddAdFrame(RectTransform card)
        {
            var image=card.GetComponent<Image>();
            var shadow=card.gameObject.AddComponent<Shadow>();
            shadow.effectColor=new Color(0f,0f,0f,.34f);
            shadow.effectDistance=new Vector2(0f,-9f);
            var outline=card.gameObject.AddComponent<Outline>();
            outline.effectColor=new Color(.06f,.09f,.10f,.60f);
            outline.effectDistance=new Vector2(2f,2f);
            image.raycastTarget=true;
        }

        private void AddOutlineAndShadow(Image image)
        {
            var shadow=image.gameObject.AddComponent<Shadow>();
            shadow.effectColor=new Color(0f,0f,0f,.16f);
            shadow.effectDistance=new Vector2(0f,-8f);
            var outline=image.gameObject.AddComponent<Outline>();
            outline.effectColor=new Color(.88f,.91f,.91f);
            outline.effectDistance=new Vector2(1f,1f);
        }

        private void SpawnInterstitial(int index)
        {
            PlaySfx("sfx_whoosh");
            // Parent directly to the root Canvas so this full-screen blocker is above every page/ad layer.
            var overlay=Panel(canvas.transform,"Interstitial_"+spawnCount,new Color(0f,0f,0f,.97f),Vector2.zero,Vector2.one,Vector2.zero,Vector2.zero);
            overlay.offsetMin=Vector2.zero;
            overlay.offsetMax=Vector2.zero;
            var overlayImage=overlay.GetComponent<Image>();
            overlayImage.color=new Color(0f,0f,0f,.97f);
            // Keep the dimming Image independent from any Selectable/CanvasRenderer tint.
            overlayImage.raycastTarget=false;
            overlay.SetAsLastSibling();
            var ad=new Ad{rect=overlay,kind=7,createdAt=Time.unscaledTime,readyAt=Time.unscaledTime+Random.Range(1f,2f)};
            ads.Add(ad);
            var blockerGraphic=Panel(overlay,"BackdropBlocker",new Color(0f,0f,0f,0f),Vector2.zero,Vector2.one,Vector2.zero,Vector2.zero);
            var blocker=blockerGraphic.gameObject.AddComponent<Button>();
            blocker.targetGraphic=blockerGraphic.GetComponent<Image>();
            DisableButtonTint(blocker);
            blocker.onClick.AddListener(()=>GameOver("暗い背景をタップしてしまった！"));
            float width=Mathf.Min(790f,root.rect.width-70f);
            float height=Mathf.Min(930f,root.rect.height-180f);
            ad.popup=Panel(overlay,"InterstitialCard",new Color(.98f,.95f,.86f),new Vector2(.5f,.5f),new Vector2(.5f,.5f),Vector2.zero,new Vector2(width,height));
            ad.popup.localScale=Vector3.one*.42f;
            ad.closeContainer=ad.popup;
            AddAdFrame(ad.popup);
            var popupButton=ad.popup.gameObject.AddComponent<Button>();
            popupButton.targetGraphic=ad.popup.GetComponent<Image>();
            DisableButtonTint(popupButton);
            popupButton.onClick.AddListener(()=>GameOver("広告の本体をタップしてしまった！"));
            Label(ad.popup,"AdBadge","広告　・　星屑工房",28,Accent,new Vector2(.08f,.91f),new Vector2(.92f,.98f),Vector2.zero,Vector2.zero,TextAnchor.MiddleLeft,true);
            Label(ad.popup,"AdTitle","『森番の休日』\n今だけ特別キャンペーン",46,Ink,new Vector2(.08f,.55f),new Vector2(.92f,.88f),Vector2.zero,Vector2.zero,TextAnchor.MiddleCenter,true);
            Label(ad.popup,"AdCopy","★★★★★ 4.9　｜　初回限定セット\n回復パン100個つき！　残り３個！\n架空ストア「木もれ日商会」のおすすめ",36,Ink,new Vector2(.08f,.30f),new Vector2(.92f,.53f),Vector2.zero,Vector2.zero,TextAnchor.MiddleCenter);
            AddButton(ad.popup,"AdOffer","特別セットを見てみる",34,new Color(.98f,.75f,.35f),new Vector2(.5f,.14f),Vector2.zero,new Vector2(Mathf.Min(540f,width-100f),88f),()=>GameOver("広告の本体をタップしてしまった！"),true);
        }

        private void SpawnVideoAd(int index)
        {
            var overlay=Panel(adLayer,"VideoAd_"+spawnCount,new Color(.025f,.035f,.045f),Vector2.zero,Vector2.one,Vector2.zero,Vector2.zero);
            overlay.SetAsLastSibling();
            var ad=new Ad{rect=overlay,kind=8,createdAt=Time.unscaledTime};
            ads.Add(ad);
            var blocker=overlay.gameObject.AddComponent<Button>();
            blocker.targetGraphic=overlay.GetComponent<Image>();
            DisableButtonTint(blocker);
            blocker.onClick.AddListener(()=>GameOver("動画広告のスキップ場所以外をタップしてしまった！"));
            float cardWidth=Mathf.Min(900f,adLayer.rect.width-72f);
            float cardHeight=Mathf.Min(1050f,adLayer.rect.height-180f);
            var card=Panel(overlay,"VideoCard",new Color(.07f,.09f,.11f),new Vector2(.5f,.5f),new Vector2(.5f,.5f),Vector2.zero,new Vector2(cardWidth,cardHeight));
            ad.popup=card;
            AddAdFrame(card);
            Label(card,"VideoHeader","広告　｜　ふしぎ映像社",26,new Color(.76f,.82f,.83f),new Vector2(.06f,.91f),new Vector2(.94f,.98f),Vector2.zero,Vector2.zero,TextAnchor.MiddleLeft,true);
            float playerWidth=Mathf.Min(790f,cardWidth-88f);
            float playerHeight=Mathf.Min(590f,cardHeight-260f);
            ad.videoPlayer=Panel(card,"VideoPlayer",new Color(.015f,.025f,.04f),new Vector2(.5f,.55f),new Vector2(.5f,.55f),Vector2.zero,new Vector2(playerWidth,playerHeight));
            Label(ad.videoPlayer,"VideoTitle","星のかけらが、くるくる。\n新作『まわる森』",36,Color.white,new Vector2(.08f,.68f),new Vector2(.92f,.95f),Vector2.zero,Vector2.zero,TextAnchor.MiddleCenter,true);
            Color[] shapeColors={new Color(.28f,.88f,.76f),new Color(.98f,.67f,.31f),new Color(.76f,.56f,.98f)};
            for(int i=0;i<3;i++)
            {
                var shape=Panel(ad.videoPlayer,"MovingShape_"+i,shapeColors[i],new Vector2(.5f,.5f),new Vector2(.5f,.5f),Vector2.zero,new Vector2(105f-i*12f,75f-i*8f));
                ad.movingShapes.Add(shape);
            }
            ad.timer=Label(card,"VideoCountdown","広告・あと 5 秒",32,Color.white,new Vector2(.08f,.80f),new Vector2(.92f,.88f),Vector2.zero,Vector2.zero,TextAnchor.MiddleCenter,true);
            var track=Panel(ad.videoPlayer,"ProgressTrack",new Color(.22f,.27f,.29f),new Vector2(.06f,.08f),new Vector2(.94f,.08f),new Vector2(0,22),new Vector2(0,8));
            ad.progressFill=Panel(track,"ProgressFill",new Color(.20f,.83f,.72f),Vector2.zero,new Vector2(0f,1f),Vector2.zero,Vector2.zero);
            Label(card,"VideoCaption","再生中　・　映像はゲーム内の演出です",26,new Color(.68f,.73f,.74f),new Vector2(.08f,.12f),new Vector2(.92f,.19f),Vector2.zero,Vector2.zero,TextAnchor.MiddleCenter);
        }

        private void FitAdInsideSafeArea(RectTransform rect,Vector2 wantedPosition)
        {
            FitRectInside(rect,adLayer.rect,wantedPosition,32f,12f);
        }

        private static void FitRectInside(RectTransform rect,Rect bounds,Vector2 wantedPosition,float padding=32f,float margin=12f)
        {
            float availableWidth=Mathf.Max(1f,bounds.width-padding);
            float availableHeight=Mathf.Max(1f,bounds.height-padding);
            float factor=Mathf.Min(1f,Mathf.Min(availableWidth/Mathf.Max(1f,rect.sizeDelta.x),availableHeight/Mathf.Max(1f,rect.sizeDelta.y)));
            rect.sizeDelta*=factor;
            float halfW=bounds.width*.5f,halfH=bounds.height*.5f;
            float maxX=Mathf.Max(0f,halfW-rect.sizeDelta.x*.5f-margin);
            float maxY=Mathf.Max(0f,halfH-rect.sizeDelta.y*.5f-margin);
            rect.anchoredPosition=new Vector2(Mathf.Clamp(wantedPosition.x,-maxX,maxX),Mathf.Clamp(wantedPosition.y,-maxY,maxY));
        }

        private void AddClose(Ad ad, Vector2 anchor, string label, bool fake, int size, bool round=false)
        {
            RectTransform host=ad.closeContainer!=null?ad.closeContainer:ad.rect;
            var closeSize=Mathf.Min(size+24f,Mathf.Min(host.rect.width*.30f,host.rect.height*.34f));
            var closeFontSize=Mathf.Max(1,Mathf.FloorToInt(Mathf.Min(size,closeSize*.65f)));
            UnityEngine.Events.UnityAction onClose=()=>{
                if(fake){GameOver("ニセの × だった！ 怪しいサイトへ…");return;}
                if(ad.kind==4 && Time.unscaledTime<ad.readyAt){GameOver("動画の途中で × をタップ！");return;}
                RemoveAd(ad);
            };
            var b=round
                ? AddRoundCloseButton(host,"Close_"+(fake?"Fake":"Real")+"_Round",anchor,closeSize,onClose)
                : AddButton(host,"Close_"+(fake?"Fake":"Real"),label,closeFontSize,new Color(.96f,.96f,.94f),anchor,Vector2.zero,new Vector2(closeSize,closeSize),onClose);
            var closeRect=b.GetComponent<RectTransform>();
            var inset=closeRect.sizeDelta*.5f;
            closeRect.anchoredPosition=new Vector2(anchor.x>.5f?-inset.x:inset.x,anchor.y>.5f?-inset.y:inset.y);
            ClampCloseToCard(closeRect,host);
            if(!fake) { ad.close=b; ad.moveAt=Time.time+.7f; }
        }



        // ---- 効果音（Resources/Sounds の合成音） ----
        private void SetupAudio()
        {
            if(FindFirstObjectByType<AudioListener>()==null) EnsureMainCamera().gameObject.AddComponent<AudioListener>();
            sfxSource=gameObject.AddComponent<AudioSource>();
            sfxSource.playOnAwake=false;
            sfxSource.spatialBlend=0f;
        }

        private void PlaySfx(string name,float volume=1f)
        {
            if(sfxSource==null) return;
            if(!sfxClips.TryGetValue(name,out var clip))
            {
                clip=Resources.Load<AudioClip>("Sounds/"+name);
                sfxClips[name]=clip;
            }
            if(clip!=null) sfxSource.PlayOneShot(clip,volume);
        }

        // ---- 丸型の×ボタン ----
        // スマホ広告によくある「黒い丸に白い×」。テクスチャはコードで1回だけ作って使い回す
        private static Sprite roundCloseSprite;

        private static Sprite GetRoundCloseSprite()
        {
            if(roundCloseSprite!=null) return roundCloseSprite;
            const int n=128;
            var tex=new Texture2D(n,n,TextureFormat.RGBA32,false); tex.filterMode=FilterMode.Bilinear; tex.wrapMode=TextureWrapMode.Clamp;
            var px=new Color32[n*n];
            Vector2 c=new Vector2(n*.5f,n*.5f);
            Vector2 a1=c+new Vector2(-21,-21),a2=c+new Vector2(21,21),b1=c+new Vector2(-21,21),b2=c+new Vector2(21,-21);
            for(int y=0;y<n;y++)
                for(int x=0;x<n;x++)
                {
                    Vector2 p=new Vector2(x+.5f,y+.5f);
                    float d=Vector2.Distance(p,c);
                    float fill=Mathf.Clamp01(62f-d);                 // 円の内側（ふちはなめらかに）
                    float ring=Mathf.Clamp01(3.2f-Mathf.Abs(d-57f)); // 白いふち
                    float cross=Mathf.Clamp01(5.2f-Mathf.Min(DistanceToSegment(p,a1,a2),DistanceToSegment(p,b1,b2)));
                    float white=Mathf.Max(ring,cross)*fill;
                    Color dark=new Color(.08f,.08f,.10f,.80f*fill);
                    Color col=Color.Lerp(dark,new Color(1,1,1,fill),white);
                    px[y*n+x]=col;
                }
            tex.SetPixels32(px); tex.Apply(false,true);
            roundCloseSprite=Sprite.Create(tex,new Rect(0,0,n,n),new Vector2(.5f,.5f),n);
            return roundCloseSprite;
        }

        private Button AddRoundCloseButton(Transform host,string name,Vector2 anchor,float size,UnityEngine.Events.UnityAction action)
        {
            var r=Panel(host,name,Color.white,anchor,anchor,Vector2.zero,new Vector2(size,size));
            var img=r.GetComponent<Image>(); img.sprite=GetRoundCloseSprite(); img.preserveAspect=true;
            var b=r.gameObject.AddComponent<Button>(); b.targetGraphic=img; DisableButtonTint(b); b.onClick.AddListener(action);
            return b;
        }

        // 動画広告：スキップを押すとアプリ紹介のエンドカードに切り替わり、少しして丸い×が出る
        private void ShowVideoEndCard(Ad ad)
        {
            if(!playing || ad.skipped) return;
            ad.skipped=true;
            PlaySfx("sfx_skip");
            if(ad.close!=null) { Destroy(ad.close.gameObject); ad.close=null; }
            if(ad.videoPlayer!=null) ad.videoPlayer.gameObject.SetActive(false);
            if(ad.timer!=null) ad.timer.text="広告";
            var card=ad.popup!=null?ad.popup:ad.rect;
            foreach(Transform child in card) if(child.name=="VideoCaption") child.gameObject.SetActive(false);
            ad.closeContainer=card;
            var end=Panel(card,"EndCard",new Color(.97f,.98f,.98f),new Vector2(.06f,.10f),new Vector2(.94f,.78f),Vector2.zero,Vector2.zero);
            ad.endCard=end;
            var endButton=end.gameObject.AddComponent<Button>(); endButton.targetGraphic=end.GetComponent<Image>(); DisableButtonTint(endButton);
            endButton.onClick.AddListener(()=>GameOver("アプリの紹介ページに飛ばされた！"));
            var icon=Panel(end,"AppIcon",new Color(.20f,.62f,.55f),new Vector2(.5f,.72f),new Vector2(.5f,.72f),Vector2.zero,new Vector2(190,190));
            AddAdFrame(icon);
            Panel(icon,"IconShapeA",new Color(.98f,.67f,.31f),new Vector2(.5f,.5f),new Vector2(.5f,.5f),new Vector2(-28,18),new Vector2(70,52)).localRotation=Quaternion.Euler(0,0,14);
            Panel(icon,"IconShapeB",new Color(.76f,.56f,.98f),new Vector2(.5f,.5f),new Vector2(.5f,.5f),new Vector2(30,-22),new Vector2(62,46)).localRotation=Quaternion.Euler(0,0,-10);
            Label(end,"AppName","まわる森 〜星のかけら〜",42,Ink,new Vector2(.06f,.44f),new Vector2(.94f,.54f),Vector2.zero,Vector2.zero,TextAnchor.MiddleCenter,true);
            Label(end,"AppMeta","★★★★★ 4.7　｜　パズル　｜　基本無料",30,new Color(.42f,.47f,.48f),new Vector2(.06f,.35f),new Vector2(.94f,.43f),Vector2.zero,Vector2.zero,TextAnchor.MiddleCenter);
            var install=AddButton(end,"Install","インストール",36,new Color(.18f,.52f,.95f),new Vector2(.5f,.17f),Vector2.zero,new Vector2(460,100),()=>GameOver("インストールボタンを押してしまった！"),true);
            ad.endCardAt=Time.unscaledTime+Random.Range(.8f,1.6f);
        }

        private static void ClampCloseToCard(RectTransform close,RectTransform card)
        {
            var p=close.anchoredPosition;
            var anchorCenter=new Vector2((close.anchorMin.x-.5f)*card.rect.width,(close.anchorMin.y-.5f)*card.rect.height);
            var actualCenter=anchorCenter+p;
            float maxX=Mathf.Max(0f,card.rect.width*.5f-close.rect.width*.5f);
            float maxY=Mathf.Max(0f,card.rect.height*.5f-close.rect.height*.5f);
            actualCenter.x=Mathf.Clamp(actualCenter.x,-maxX,maxX);
            actualCenter.y=Mathf.Clamp(actualCenter.y,-maxY,maxY);
            close.anchoredPosition=actualCenter-anchorCenter;
        }

        private void RemoveAd(Ad ad)
        {
            if(!playing || !ads.Contains(ad)) return;
            ads.Remove(ad); Destroy(ad.rect.gameObject); remaining--;
            PlaySfx("sfx_close");
            if(ad.kind==6 && !ad.duplicate) { remaining++; Spawn(6,Random.Range(0,6),true); PlaySfx("sfx_spawn",.8f); }
            if(remaining<=0) ClearStage();
        }

        // ---- クリア画面 ----
        // ふつうは「クリア！」の画面。低い確率で、その画面自体が広告（×で閉じる。ボタンを押すと失敗）
        private const float FakeClearChance=.15f;

        private void ClearStage()
        {
            playing=false; ClearChildren(adLayer);
            if(!usedTestSkip) SaveBestStage(stage+1);
            status.text=$"{StageLabel()}　・　クリア！";
            PlaySfx("sfx_clear");
            bool fake=forceFakeClear || (stage>=1 && Random.value<FakeClearChance);
            forceFakeClear=false;
            ShowClearPopup(fake);
        }

        private void ShowClearPopup(bool fake)
        {
            if(clearPopup!=null) Destroy(clearPopup);
            var overlay=Panel(canvas.transform,"ClearPopup",new Color(0f,0f,0f,.6f),Vector2.zero,Vector2.one,Vector2.zero,Vector2.zero);
            clearPopup=overlay.gameObject;
            overlay.SetAsLastSibling();
            var card=Panel(overlay,"ClearCard",Color.white,new Vector2(.5f,.5f),new Vector2(.5f,.5f),Vector2.zero,new Vector2(860,900));
            AddAdFrame(card);
            if(fake)
            {
                // 広告のときだけ、カード全体を押しても失敗（本物のクリア画面は押しても何も起きない）
                var cardButton=card.gameObject.AddComponent<Button>(); cardButton.targetGraphic=card.GetComponent<Image>(); DisableButtonTint(cardButton);
                cardButton.onClick.AddListener(()=>GameOver("クリア画面まで広告だった！"));
            }
            Panel(card,"ClearBand",Accent,new Vector2(0f,.80f),Vector2.one,Vector2.zero,Vector2.zero);
            Label(card,"ClearTitle","CLEAR!",96,Color.white,new Vector2(.05f,.81f),new Vector2(.95f,.99f),Vector2.zero,Vector2.zero,TextAnchor.MiddleCenter,true);
            Label(card,"ClearMessage","広告を全部消せたね！",50,Ink,new Vector2(.06f,.62f),new Vector2(.94f,.76f),Vector2.zero,Vector2.zero,TextAnchor.MiddleCenter,true);
            Label(card,"ClearStars","★　★　★",64,new Color(.98f,.73f,.20f),new Vector2(.06f,.49f),new Vector2(.94f,.61f),Vector2.zero,Vector2.zero,TextAnchor.MiddleCenter,true);
            Label(card,"ClearTime",$"{StageLabel()}　　タイム {elapsed:F1} 秒",36,new Color(.42f,.47f,.48f),new Vector2(.06f,.40f),new Vector2(.94f,.48f),Vector2.zero,Vector2.zero,TextAnchor.MiddleCenter);
            Label(card,"ClearHint","ごほうびに、チラシガールの取材記事をどうぞ",32,Ink,new Vector2(.06f,.31f),new Vector2(.94f,.39f),Vector2.zero,Vector2.zero,TextAnchor.MiddleCenter);
            AddButton(card,"ReadArticle","記事を読む ▶",40,Accent,new Vector2(.5f,.15f),Vector2.zero,new Vector2(560,110),()=>{
                if(fake){GameOver("クリア画面まで広告だった！");return;}
                PlaySfx("sfx_click");
                CloseClearPopup();
            },true);
            if(fake)
            {
                // よく見るとわかる「広告」の目印
                Label(card,"AdBadge","広告",24,new Color(.55f,.6f,.61f),new Vector2(.03f,.005f),new Vector2(.30f,.05f),Vector2.zero,Vector2.zero,TextAnchor.MiddleLeft);
                Label(card,"Sponsor","提供：ふしぎ映像社",24,new Color(.55f,.6f,.61f),new Vector2(.45f,.005f),new Vector2(.97f,.05f),Vector2.zero,Vector2.zero,TextAnchor.MiddleRight);
                StartCoroutine(ShowFakeClearClose(card));
            }
        }

        private IEnumerator ShowFakeClearClose(RectTransform card)
        {
            yield return new WaitForSecondsRealtime(.8f);
            if(card==null || clearPopup==null || ended) yield break;
            const float size=64f;
            var b=AddRoundCloseButton(card,"FakeClearClose",new Vector2(1f,1f),size,()=>{ PlaySfx("sfx_close"); CloseClearPopup(); });
            b.GetComponent<RectTransform>().anchoredPosition=new Vector2(-size*.7f,-size*.7f);
        }

        private void CloseClearPopup()
        {
            if(clearPopup!=null) { Destroy(clearPopup); clearPopup=null; }
            if(!ended) ShowClearResult();
        }

        private void ShowClearResult()
        {
            ShowArticleForStage();
            prompt.gameObject.SetActive(false);
            status.gameObject.SetActive(true);
            status.color=Color.white;
            if(stage==FixedStageCount-1)
                status.text=$"全5ステージクリア！　タイム {elapsed:F1} 秒　｜　ここからエンドレス！";
            else
                status.text=$"ステージ {stage+1} クリア！　タイム {elapsed:F1} 秒　｜　記事を読もう";
            string nextLabel=stage>=FixedStageCount-1?"エンドレスに挑戦":"次のステージへ";
            if(stage>=FixedStageCount) nextLabel="次のステージへ";
            var old=root.Find("Next"); if(old) Destroy(old.gameObject);
            AddButton(root,"Next",nextLabel,36,Accent,new Vector2(.5f,.045f),Vector2.zero,new Vector2(500,88),()=>{ stage++; var n=root.Find("Next");if(n)Destroy(n.gameObject);StartStage(); },true);
        }

        private void GameOver(string reason)
        {
            if(ended)return;
            playing=false; ended=true; ClearChildren(adLayer);
            if(clearPopup!=null) { Destroy(clearPopup); clearPopup=null; }
            PlaySfx("sfx_fail");
            foreach(var ad in ads) if(ad.rect!=null) Destroy(ad.rect.gameObject);
            ads.Clear();
            status.gameObject.SetActive(false);
            prompt.gameObject.SetActive(false);
            pageBackground.color=Color.white;
            StartCoroutine(ShowFailureAfterFlash(reason));
        }

        private IEnumerator ShowFailureAfterFlash(string reason)
        {
            yield return new WaitForSecondsRealtime(.08f);
            pageBackground.color=new Color(.95f,.08f,.32f);
            yield return new WaitForSecondsRealtime(.08f);
            failurePage=Panel(root,"StrangeSite",new Color(.12f,.02f,.28f),Vector2.zero,Vector2.one,Vector2.zero,Vector2.zero).gameObject;
            Panel(failurePage.transform,"NeonTop",new Color(1f,.08f,.35f),new Vector2(0,.84f),Vector2.one,Vector2.zero,Vector2.zero);
            Panel(failurePage.transform,"NeonBottom",new Color(.05f,.92f,.83f),Vector2.zero,new Vector2(1,.045f),Vector2.zero,Vector2.zero);
            Label(failurePage.transform,"ScamUrl","★☆★　スペシャル当選センター　★☆★",26,Color.white,new Vector2(.04f,.87f),new Vector2(.96f,.96f),Vector2.zero,Vector2.zero,TextAnchor.MiddleCenter,true);
            failureHeading=Label(failurePage.transform,"ScamHeading","おめでとうございます！！",48,new Color(1f,.96f,.22f),new Vector2(.04f,.69f),new Vector2(.96f,.83f),Vector2.zero,Vector2.zero,TextAnchor.MiddleCenter,true);
            Label(failurePage.transform,"ScamBody",$"あなたは本日の記念すべき訪問者！\n\n{reason}\n\n賞品：巨大な紙の王冠（自分で折ろう）\n発送方法：そよ風に乗せてお届け\n\n※これはゲーム内の架空ページです。\nボタンを押して攻略サイトへ戻ろう。",36,Color.white,new Vector2(.08f,.29f),new Vector2(.92f,.66f),Vector2.zero,Vector2.zero,TextAnchor.MiddleCenter);
            Label(failurePage.transform,"ScamSeal","当選？　たぶん！　超ラッキー！",32,new Color(.2f,1f,.76f),new Vector2(.08f,.20f),new Vector2(.92f,.27f),Vector2.zero,Vector2.zero,TextAnchor.MiddleCenter,true);
            Label(failurePage.transform,"Record",$"到達：STAGE {stage+1}　　最高記録：STAGE {Mathf.Max(LoadBestStage(),0)} クリア",30,Color.white,new Vector2(.08f,.145f),new Vector2(.92f,.195f),Vector2.zero,Vector2.zero,TextAnchor.MiddleCenter,true);
            AddButton(failurePage.transform,"Retry","攻略サイトへ戻る",32,new Color(1f,.78f,.16f),new Vector2(.5f,.105f),Vector2.zero,new Vector2(500,95),()=>{
                if(failurePage!=null) Destroy(failurePage);
                failurePage=null; failureHeading=null; pageBackground.color=Paper;
                status.gameObject.SetActive(true); articleScroll.gameObject.SetActive(false); titlePanel.SetActive(false); prompt.gameObject.SetActive(false);
                stage=0; ended=false; StartStage();
            },true);
        }

        private RectTransform Panel(Transform parent,string name,Color color,Vector2 amin,Vector2 amax,Vector2 pos,Vector2 size)
        {
            var go=new GameObject(name,typeof(RectTransform),typeof(Image));go.transform.SetParent(parent,false);
            var r=go.GetComponent<RectTransform>();r.anchorMin=amin;r.anchorMax=amax;r.anchoredPosition=pos;r.sizeDelta=size;
            var i=go.GetComponent<Image>();i.color=color;return r;
        }
        private Text Label(Transform parent,string name,string value,int size,Color color,Vector2 amin,Vector2 amax,Vector2 pos,Vector2 delta,TextAnchor align,bool bold=false)
        {
            var go=new GameObject(name,typeof(RectTransform),typeof(Text));go.transform.SetParent(parent,false);var r=go.GetComponent<RectTransform>();r.anchorMin=amin;r.anchorMax=amax;r.anchoredPosition=pos;r.sizeDelta=delta;
            var t=go.GetComponent<Text>();t.font=bold?boldFont:regularFont;t.text=value;t.fontSize=size;t.color=color;t.alignment=align;t.horizontalOverflow=HorizontalWrapMode.Wrap;t.verticalOverflow=VerticalWrapMode.Overflow;t.raycastTarget=false;return t;
        }
        private Button AddButton(Transform parent,string name,string value,int size,Color color,Vector2 anchor,Vector2 pos,Vector2 dims,UnityEngine.Events.UnityAction action,bool bold=true)
        {
            var r=Panel(parent,name,color,anchor,anchor,pos,dims);var b=r.gameObject.AddComponent<Button>();b.targetGraphic=r.GetComponent<Image>();DisableButtonTint(b);b.onClick.AddListener(action);
            Label(r,"Label",value,size,color==Accent?Color.white:Ink,Vector2.zero,Vector2.one,Vector2.zero,new Vector2(-8,-8),TextAnchor.MiddleCenter,bold);return b;
        }
        private static void DisableButtonTint(Selectable selectable)
        {
            selectable.transition=Selectable.Transition.None;
        }
        private static void ClearChildren(Transform t){for(int i=t.childCount-1;i>=0;i--)Destroy(t.GetChild(i).gameObject);}
    }
}
