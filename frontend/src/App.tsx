import { BrowserRouter, Routes, Route, Navigate } from "react-router-dom";
import { AuthProvider, useAuth } from "./context/AuthContext";
import { PlaybackProvider } from "./context/PlaybackContext";
import { DiscordProvider } from "./context/DiscordContext";
import { PcProvider } from "./context/PcContext";
import { PhoneProvider } from "./context/PhoneContext";
import { SettingsProvider } from "./context/SettingsContext";
import { LoginPage } from "./pages/LoginPage";
import { CallbackPage } from "./pages/CallbackPage";
import { PlaybackPage } from "./pages/PlaybackPage";
import { HomePage } from "./pages/HomePage";
import { SettingsPage } from "./pages/SettingsPage";
import { AddPhotoPage } from "./pages/AddPhotoPage";
import { PhoneToasts } from "./components/phone/PhoneToasts";
import { PhoneCallOverlay } from "./components/phone/PhoneCallOverlay";
import { ClipToasts } from "./components/clips/ClipToasts";
import { ToastStackProvider } from "./components/toasts/ToastStack";
import { LoadingSpinner } from "./components/LoadingSpinner";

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
 * Phone text popups, the ringing-call screen and the clip toast over every screen, while
 * logged in (their streams need the session).
 */
function PhoneLayer() {
  const { isAuthenticated } = useAuth();
  return isAuthenticated ? (
    <>
      <ClipToasts />
      <PhoneToasts />
      <PhoneCallOverlay />
    </>
  ) : null;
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
                  <ToastStackProvider>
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
