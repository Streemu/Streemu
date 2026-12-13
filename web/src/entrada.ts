// A tela de boas-vindas (/app para quem ainda não entrou). Só guarda o convite do endereço e apaga o fragmento da barra; o resto é HTML puro.
// Sem sala, sem sessão, sem rede: nada daqui fala com o servidor.

import "./entrada.css";
import { guardarConviteDoEndereco } from "./entrada-convite";

guardarConviteDoEndereco();
