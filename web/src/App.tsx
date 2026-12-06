import { Navigate, Route, Routes } from "react-router-dom";
import { getLocalKey } from "./lib/api";
import { Shell } from "./ui/Shell";
import { LoginPage } from "./pages/LoginPage";
import { HomePage } from "./pages/HomePage";
import { PlanPage } from "./pages/PlanPage";
import { ScenariosPage } from "./pages/ScenariosPage";
import { EnergyPage } from "./pages/EnergyPage";
import { EquipmentsPage } from "./pages/EquipmentsPage";
import { PlusRoutes } from "./pages/PlusPages";

function RequireAuth({ children }: { children: React.ReactNode }) {
  if (!getLocalKey()) return <Navigate to="/login" replace />;
  return children;
}

export default function App() {
  return (
    <Routes>
      <Route path="/login" element={<LoginPage />} />
      <Route
        element={
          <RequireAuth>
            <Shell />
          </RequireAuth>
        }
      >
        <Route index element={<HomePage />} />
        <Route path="equipements" element={<EquipmentsPage />} />
        <Route path="maison" element={<PlanPage />} />
        <Route path="scenarios" element={<ScenariosPage />} />
        <Route path="energie" element={<EnergyPage />} />
        <Route path="plus/*" element={<PlusRoutes />} />
      </Route>
      <Route path="*" element={<Navigate to="/" replace />} />
    </Routes>
  );
}
