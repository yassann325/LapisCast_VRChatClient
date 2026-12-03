
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;
using VRC.SDK3.Rendering;
using VRC.Udon.Common.Interfaces;
using System;

namespace LapisCast {
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class LapisCastClockConnectorBase : LapisCastBehaviour
    {
        [SerializeField]
        protected bool ReadTimestampEnabled = true;
        [SerializeField]
        protected bool IgnoreRTSPStreamTimeSource = true;

        [Space(20)]
        [SerializeField]
        protected float ClockUpdateInterval = 3f; // ストリームからタイムスタンプを読み出すインターバル時間 (秒)
        [SerializeField]
        protected float ReadTimestampWait = 5f; // 動画再生が始まってからタイムスタンプを読み出すまでの遅延時間 (秒)
        [SerializeField]
        protected bool ForceApplyTime = false; // 補完や増加速度の検証をせずに常にタイムスタンプを適用する
        [SerializeField]
        protected uint TextureSamplingHeight = 4; // プレーヤーからタイムスタンプを読み出す際のサンプリングする高さ(px)
        [SerializeField]
        protected Material FlipAjustMaterial;// プレーヤーからの画像の上下反転補正用のマテリアル
        [SerializeField]
        protected RenderTexture FlipAjustRTexture; // プレーヤーからの画像の上下反転補正用のコピーテクスチャ
        protected double Stream_Unity_DiffTime = 0;
        protected ushort StreamTime_Mismatch_Count = 0; // 読み出したデータのタイムスタンプが想定値からずれすぎていた回数
        protected float LastClockCheckTime = 0f;
        protected float VideoPlayer_PlayingTime = 0; // isPlaying がtrueになってからの経過時間

        [Space(20)]
        [SerializeField]
        protected bool AutoVideoPlayerReload = true; // タイムスタンプのずれを検出した際に自動でReloadリクエストをトリガーするか
        [SerializeField]
        protected ushort ReloadTriggerFailCount = 3; // タイムスタンプのずれによって再読み込みする閾値
        [SerializeField]
        protected float AbnormalityTimeSkew = 0.1f; // 異常とみなす配信内とUnity内の時間の進み方のずれ

        private bool connectorStatus = false;
        public bool ConnectorStatus => connectorStatus;

        void Start()
        {
            LapisCastBehaviourInit();
            GetLapisCastCore().RegistrationClockConnector(this);
            LastClockCheckTime = Time.unscaledTime;
        }

        // ClockConnectorオフ時にLapisCastの時間軸をUnixに固定する
        void OnDisable() {
            RequestFallbackStandaloneTime();
        }

        // StandaloneTimeへのフォールバックをリクエスト
        protected void RequestFallbackStandaloneTime(){
            connectorStatus = false;
        }

        // StandaloneTimeへのフォールバック解除をリクエスト
        protected void RequestUnFallbackStandaloneTime(){
            connectorStatus = true;
        }

        protected void ResetStreamTimeInfo()
        {
            Stream_Unity_DiffTime = 0;
            StreamTime_Mismatch_Count = 0;
            VideoPlayer_PlayingTime = 0;
        }

        // =========================== //

        public void RequestReadTimeDataTexture(Texture texture)
        {
            // Ajust Platform Texture Upside
            VRCGraphics.Blit(texture, FlipAjustRTexture, FlipAjustMaterial);
            // GPU ReadBack Sampling
            VRCAsyncGPUReadback.Request(FlipAjustRTexture, 0, (IUdonEventReceiver)this);
        }

        public override void OnAsyncGpuReadbackComplete(VRCAsyncGPUReadbackRequest request)
        {
            if (request.hasError)
            {
                // Debug.LogError("GPU readback error!");
                return;
            }
            else
            {
                var px = new Color32[FlipAjustRTexture.width * FlipAjustRTexture.height];
                bool result = request.TryGetData(px);
                if(!result){
                    return;
                }
                // Debug.Log("GPU readback success: " + result);
                // Debug.Log("GPU readback size: " + FlipAjustRTexture.width + " x " + FlipAjustRTexture.height);

                SamplingTimestampData(
                    TimestampConvert_ColorToDouble(
                        ReadTimestampOnPixels(px)
                    )
                );
            }
        }


        // Color32[]からlong部分を読み取り
        private Color32[] ReadTimestampOnPixels(Color32[] px)
        {
            Color32[] dpx = new Color32[65];
            for(int i = 0; i < dpx.Length; i++){
                // テスクチャ下部の場所をサンプリングする
                // x: 0 ~ width  y: 4
                int pxIndex = (FlipAjustRTexture.width * i / dpx.Length + FlipAjustRTexture.width / (dpx.Length * 2)) + (int)TextureSamplingHeight * FlipAjustRTexture.width;
                dpx[i] = px[pxIndex];
            }

            // longとしてデコードできるタイムスタンプかをを検証
            bool checkok = false;
            for (int i = 0; i < dpx.Length; i++)
            {
                if (i == 64)
                {
                    if (dpx[i].r > 240 && dpx[i].g < 128 && dpx[i].b < 128)
                    {
                       checkok = true; 
                    }
                    else
                    {
                        break;
                    }
                }
                else
                {
                    if (dpx[i].r < 220 || dpx[i].g < 100)
                    {
                        break;
                    }
                }
            }

            if (checkok)
            {
                return dpx;
            }
            else{
                return null;
            }
        }

        // Color32[64]からlongに変換して適用
        private double TimestampConvert_ColorToDouble(Color32[] longDataPixels)
        {
            if (!Utilities.IsValid(longDataPixels) || longDataPixels.Length != 65)
            {
                return double.NaN;
            }

            long value = 0;
            for(int i = 0; i < 64; i++){
                if(longDataPixels[i].b > 128){
                    value |= (1L << (63 - i));
                }
                // Debug.Log(i + " | " + pxIndex);
            }

            // Current Stream Timestamp
            return (double)value / 1000.0;
        }
        
        // タイムスタンプの適用
        private void SamplingTimestampData(double timestamp)
        {
            if (double.IsNaN(timestamp))
            {
                return;
            }

            // Current Stream Timestamp
            double streamTime = timestamp;
            double stream_Unity_DiffTime = streamTime - Time.time;

            if (ForceApplyTime)
            {
                RequestUnFallbackStandaloneTime();
                GetLapisCastCore().AdjustStreamTimelineClock(streamTime, true);
            }
            else
            {      
                // プレイヤーがActiveになった最初の1度は関係なく適用
                if (Stream_Unity_DiffTime < 0.0001)
                {
                    RequestUnFallbackStandaloneTime();
                    GetLapisCastCore().AdjustStreamTimelineClock(streamTime, true);
                    Stream_Unity_DiffTime = stream_Unity_DiffTime;
                }
                // ゲーム内経過時間と読み出したタイムスタンプが同期していれば適用
                else if (Math.Abs(Stream_Unity_DiffTime - stream_Unity_DiffTime) < AbnormalityTimeSkew)
                {
                    RequestUnFallbackStandaloneTime();
                    GetLapisCastCore().AdjustStreamTimelineClock(streamTime, false);
                    Stream_Unity_DiffTime = stream_Unity_DiffTime;

                    // 正常値が読み出せた場合は StreamTime_Mismatch_Count をリセット
                    StreamTime_Mismatch_Count = 0;
                }
                // ラグなどでずれが蓄積した場合
                else
                {
                    StreamTime_Mismatch_Count++;
                }
            }
        }
    }
}
