namespace Lockyaw.VoiceChat {

    // Accepts locally encoded frames for delivery on a route.
    internal interface IVoiceFrameSink {

        bool Submit(VoiceRouteId routeId, VoiceFrame frame);

    }

}
