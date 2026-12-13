import { BrowserRouter, Navigate, Route, Routes } from "react-router-dom";
import { Navbar } from "./components/Navbar";
import { ConnectPage } from "./pages/ConnectPage";
import { HomeConnectPage } from "./pages/HomeConnectPage";

export function App() {
  return (
    <BrowserRouter>
      <Navbar />
      <Routes>
        <Route path="/" element={<HomeConnectPage />} />
        <Route path="/connect/:deviceId" element={<ConnectPage />} />
        <Route path="*" element={<Navigate to="/" replace />} />
      </Routes>
    </BrowserRouter>
  );
}
