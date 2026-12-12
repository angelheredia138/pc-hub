import { useEffect, useRef } from "react";
import { BrowserRouter, Routes, Route, Navigate, useNavigate } from "react-router-dom";
import { AuthProvider, useAuth } from "./context/AuthContext";
import { PlaybackProvider } from "./context/PlaybackContext";
import { DiscordProvider } from "./context/DiscordContext";
import { PcProvider } from "./context/PcContext";
import { PhoneProvider } from "./context/PhoneContext";
import { SettingsProvider, useSettings } from "./context/SettingsContext";
import { LoginPage } from "./pages/LoginPage";
import { CallbackPage } from "./pages/CallbackPage";
import { PlaybackPage } from "./pages/PlaybackPage";
import { HomePage } from "./pages/HomePage";
import { SettingsPage } from "./pages/SettingsPage";
import { AddPhotoPage } from "./pages/AddPhotoPage";
import { PhoneToasts } from "./components/phone/PhoneToasts";
import { PhoneCallOverlay } from "./components/phone/PhoneCallOverlay";
import { BoboToasts } from "./components/bobo/BoboToasts";
import { ClipToasts } from "./components/clips/ClipToasts";
import { ToastStackProvider } from "./components/toasts/ToastStack";
import { LoadingSpinner } from "./components/LoadingSpinner";
import { usePc } from "./hooks/usePc";

/**
 * Route guard that redirects unauthenticated users to the login page.
 */
function ProtectedRoute({ children }: { children: React.ReactNode }) {
  const { isAuthenticated, isLoading } = useAuth();

  if (isLoading) {
    return <LoadingSpinner message="Checking session..." />;
  }

  if (!isAuthenticated) {
    return <Navigate to="/login" replace />;
  }

  return <>{children}</>;
}

/**
 * Route guard that redirects authenticated users away from login.
 */
function PublicRoute({ children }: { children: React.ReactNode }) {
  const { isAuthenticated, isLoading } = useAuth();

  if (isLoading) {
    return <LoadingSpinner message="Checking session..." />;
  }

  if (isAuthenticated) {
    return <Navigate to="/" replace />;
  }

  return <>{children}</>;
}

function AppRoutes() {
  return (
    <Routes>
      <Route
        path="/login"
        element={
          <PublicRoute>
            <LoginPage />
          </PublicRoute>
        }
      />
      <Route path="/callback" element={<CallbackPage />} />
      <Route
        path="/"
        element={
          <ProtectedRoute>
            <HomePage />
          </ProtectedRoute>
        }
      />
      <Route
        path="/media"
        element={
          <ProtectedRoute>
            <PlaybackPage />
          </ProtectedRoute>
        }
      />
      <Route
        path="/settings"
        element={
          <ProtectedRoute>
            <SettingsPage />
          </ProtectedRoute>
        }
      />
      {/* Opened on a phone from the settings screen's QR code: no login there; the
          link's token is the key. */}
      <Route path="/add-photo/:token" element={<AddPhotoPage />} />
      {/* Catch-all redirect */}
      <Route path="*" element={<Navigate to="/" replace />} />
    </Routes>
  );
}

/**
 * Phone text popups, the ringing-call screen, and the clip and Bobo toasts over every screen, while
 * logged in (their streams need the session).
 */
function PhoneLayer() {
  const { isAuthenticated } = useAuth();
  return isAuthenticated ? (
    <>
      <BoboToasts />
      <ClipToasts />
      <PhoneToasts />
      <PhoneCallOverlay />
    </>
  ) : null;
}

/**
 * Re-reads the settings when the PC's listening for "Bobo" stops matching them: "Bobo, do
 * not disturb" turns it off on the Pi, and the switch in Settings should say so (and a
 * later save shouldn't turn it back on).
 */
function SettingsFollower() {
  const { settings, reload } = useSettings();
  const isEnabled = usePc().bobo?.isEnabled;
  const wanted = settings.boboVoice !== false;
  useEffect(() => {
    if (isEnabled === false && wanted) reload();
  }, [isEnabled, wanted, reload]);
  return null;
}

/** Where "Bobo, go home / go to settings / go to music" takes the screen. */
const BOBO_PAGES: Record<string, string> = { home: "/", settings: "/settings", music: "/media" };

/** Opens the page Bobo was asked for, once per answer. */
function BoboNavigator() {
  const moment = usePc().bobo?.moment;
  const navigate = useNavigate();
  const done = useRef<string | null>(null);
  const target = moment?.phase === "reply" && moment.navigate ? BOBO_PAGES[moment.navigate] : undefined;
  const key = target ? `${moment!.id}:${moment!.at}` : null;
  useEffect(() => {
    if (!target || !key || key === done.current) return;
    done.current = key;
    navigate(target);
  }, [target, key, navigate]);
  return null;
}

function App() {
  return (
    <BrowserRouter>
      <SettingsProvider>
        <AuthProvider>
          <PlaybackProvider>
            <DiscordProvider>
              <PcProvider>
                <PhoneProvider>
                  <SettingsFollower />
                  <ToastStackProvider>
                    <BoboNavigator />
                    <AppRoutes />
                    <PhoneLayer />
                  </ToastStackProvider>
                </PhoneProvider>
              </PcProvider>
            </DiscordProvider>
          </PlaybackProvider>
        </AuthProvider>
      </SettingsProvider>
    </BrowserRouter>
  );
}

export default App;
