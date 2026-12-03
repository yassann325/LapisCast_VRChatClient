
using System;
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;
using VRC.SDK3.Data;

namespace LapisCast{
    public partial class LapisCastCore
    {
        // Registration LapisCastClockConnector
        private DataList LapisCastClockConnectors = new DataList();

        public void RegistrationClockConnector(LapisCastClockConnectorBase connector)
        {
            if(Utilities.IsValid(connector)){
                for(int i = 0; i < LapisCastClockConnectors.Count; i++){
                    if(LapisCastClockConnectors.TryGetValue(i, out DataToken token)){                 
                        if(object.ReferenceEquals(token.Reference, connector)){
                            return;
                        }
                    }
                }
                LapisCastClockConnectors.Add(new DataToken(connector));
            }
        }

        public bool IsExixtActiveConnector(){
            for(int i = 0; i < LapisCastClockConnectors.Count; i++){
                if(LapisCastClockConnectors.TryGetValue(i, out DataToken token)){
                    LapisCastClockConnectorBase connector = (LapisCastClockConnectorBase)token.Reference;
                    if(connector.ConnectorStatus){
                        return true;
                    }
                }
            }
            return false;
        }
    }
}