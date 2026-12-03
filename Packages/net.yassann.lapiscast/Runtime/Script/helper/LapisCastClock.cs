
using System;
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;
using VRC.SDK3.Data;
using UnityEngine.PlayerLoop;

namespace LapisCast{
    public partial class LapisCastCore
    {
        [Header("Clock Settings"), Space(3)]

        // =================================================== //
        // LapisCast Clock Vals
        [UdonSynced]
        public float StandaloneTimelineOffset = -7f;
        [SerializeField]
        private float _DefaultStandaloneTimelineOffset = 0f;

        [UdonSynced]
        public float StreamTimelineOffset = 0f;
        [SerializeField]
        private float _DefaultStreamTimelineOffset = 0f;
        [SerializeField, UdonSynced]
        private bool useStreamTimestamp = false;

        [SerializeField, UdonSynced]
        private bool forceFallbackStandaloneTime = true;

        // Adjust Target Timestamp
        private double targetAdjustSceneStartTime = 0;
        private double StreamTimeDiffTarget = 0;
        // Current Adjusting Timecursor
        private double adjustedSceneStartTime = 0;
        private double StreamTimeDiff = 0;

        // Adjust Step Average List
        private DataList unixOffsetList = new DataList();
        private DataList streamTimeOffsetList = new DataList();

        // World Init Time in Unity Client
        private double gamePlayTimeOffset = 0;

        private void ClockInit()
        {
            // Init Clock
            adjustedSceneStartTime = targetAdjustSceneStartTime = GetLocalHostUnixTime();
            gamePlayTimeOffset = Time.time;
        }

        private void ClockUpdate()
        {
            // Update Clock
            adjustedSceneStartTime = MoveTowardsDouble(adjustedSceneStartTime, targetAdjustSceneStartTime, Time.deltaTime*0.1f);
            StreamTimeDiff = MoveTowardsDouble(StreamTimeDiff, StreamTimeDiffTarget, Time.deltaTime*0.1f);
        }

        //======================================================//
        // Clock Functions

        //getHostTimestamp
        public double GetLocalHostUnixTime(){
            DateTime now = DateTime.UtcNow;
            // Unixエポック（1970年1月1日）を定義
            DateTime unixEpoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            // 現在時刻とUnixエポックの差を求める
            TimeSpan elapsedTime = now - unixEpoch;
            // 秒単位の経過時間をdouble型で取得（小数点以下3桁まで）
            return Math.Round(elapsedTime.TotalSeconds, 3);
        }

        //======================================================//
        // LapisCast Clock
        // return UnixTime when HostBased SceneStartTime or ServerBased SceneStartTime
        public double GetUnixSceneStartTime(){
            return adjustedSceneStartTime;
        }

        public double GetVRChatInstaneActiveTime()
        {
            return Time.time - gamePlayTimeOffset;
        }

        // Adjust SceneStartTime use ServerBased Timestamp
        public void AdjustTimelineClock(double serverTime, double offsetTime){
            double newTargetAdjustSceneStartTime = serverTime + offsetTime - GetVRChatInstaneActiveTime();
            // If there is a large deviation, it is forced to be applied.
            if (Math.Abs(newTargetAdjustSceneStartTime - adjustedSceneStartTime) > 3)
            {
                adjustedSceneStartTime = newTargetAdjustSceneStartTime;
                unixOffsetList.Clear();
                unixOffsetList.Add(new DataToken(newTargetAdjustSceneStartTime));
            }
            else
            {
                unixOffsetList.Add(new DataToken(newTargetAdjustSceneStartTime));
                if(unixOffsetList.Count > 10){
                    unixOffsetList.RemoveAt(0);
                }

                double aveTime = 0;
                for(int i = 0; i < unixOffsetList.Count; i++){
                    aveTime += unixOffsetList[i].Double;
                }
                aveTime /= unixOffsetList.Count;

                targetAdjustSceneStartTime = aveTime;
            }
        }

        public double GetUnixTimestamp(){
            // シーン開始時間(補正unix)とシーン経過時間を足して LapisServerTimeを基準にしたunix時刻を作成
            return GetUnixSceneStartTime() + GetVRChatInstaneActiveTime();
        }

        private double MoveTowardsDouble(double current, double target, double maxDelta)
        {
            double difference = target - current;
            if (Math.Abs(difference) <= maxDelta)
                return target;
            return current + Math.Sign(difference) * maxDelta;
        }

        //======================================================//
        // Stream Clock
        public void AdjustStreamTimelineClock(double streamTime, bool forceApply){
            if (forceApply)
            {
                streamTimeOffsetList.Clear();
            }

            // 現在時刻とStreamTimeの違いを計測
            streamTimeOffsetList.Add(new DataToken(streamTime - GetLocalHostUnixTime()));
            if(streamTimeOffsetList.Count > 10){
                streamTimeOffsetList.RemoveAt(0);
            }

            // 現在時刻とStreamTimeのずれの平均を計算
            double aveDiffTime = 0;
            for(int i = 0; i < streamTimeOffsetList.Count; i++){
                aveDiffTime += streamTimeOffsetList[i].Double;
            }
            aveDiffTime /= streamTimeOffsetList.Count;

            StreamTimeDiffTarget = aveDiffTime;
            // If there is a large deviation, it is forced to be applied.
            if(Math.Abs(StreamTimeDiffTarget - StreamTimeDiff) > 3 || forceApply){
                StreamTimeDiff = StreamTimeDiffTarget;
            }
        }

        public double GetStreamTimestamp(){
            // ローカルホストTimeと配信側の開始時間を足して配信内のタイムスタンプを取得
            return StreamTimeDiff + GetLocalHostUnixTime();
        }


        //======================================================//
        // LapisCastで使用するタイムスタンプを取得
        public double GetTimestamp(){
            if(GetUseStreamTimestamp()){
                return GetStreamTimestamp() + StreamTimelineOffset;
            }
            else{
                return GetUnixTimestamp() + StandaloneTimelineOffset;
            }
        }

        // LapisCast Clock Param Setting
        // 使用するタイムソースの種類を設定
        public void SetUseStreamTimestamp(bool state)
        {
            Networking.SetOwner(Networking.LocalPlayer, gameObject);
            useStreamTimestamp = state;
            RequestSerialization();
        }
        // 現在のUseStreamTimestamp状態を公開
        public bool UseStreamTimestamp => useStreamTimestamp;

        // 現在どちらのタイムソースを使用しているかを取得
        public bool GetUseStreamTimestamp() { return useStreamTimestamp && (!forceFallbackStandaloneTime || IsExixtActiveConnector()); }

        // 時間軸のオフセット設定
        public void SetStandaloneTimelineOffset(float offsetTime)
        {
            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(Networking.LocalPlayer, gameObject);
            }
            StandaloneTimelineOffset = offsetTime;
            RequestSerialization();
        }

        public void SetStreamTimelineOffset(float offsetTime)
        {
            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(Networking.LocalPlayer, gameObject);
            }
            StreamTimelineOffset = offsetTime;
            RequestSerialization();
        }

        // デフォルトで設定されていたオフセットタイムを取得
        public float DefaultStandaloneTimelineOffset => _DefaultStandaloneTimelineOffset;
        public float DefaultStreamTimelineOffset => _DefaultStreamTimelineOffset;

        // forceFallbackStandaloneTimeを設定
        public void SetForceFallbackStandaloneTime(bool state)
        {
            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(Networking.LocalPlayer, gameObject);
            }
            forceFallbackStandaloneTime = state;
            RequestSerialization();
        }

        // forceFallbackStandaloneTimeの状態を取得
        public bool ForceFallbackStandaloneTime => forceFallbackStandaloneTime;
    }
}


