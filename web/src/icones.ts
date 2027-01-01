// Ícones vetoriais (spec 048, seção 6): grade 24, traço 1,6, pontas e junções redondas. Portados de UiIcons (app/Streemu/Ui/Tema/UiResources.cs, UiIcons.Draw);
// os arcos do GDI viraram arcos SVG ("A") com as mesmas pontas (ângulo em graus no sentido horário da tela, como no GDI). Nenhum innerHTML: os nós saem de createElementNS.

type Atributos = Readonly<Record<string, string | number>>;
type Parte = readonly [tag: "path" | "circle" | "ellipse" | "rect" | "g", atributos: Atributos, filhos?: readonly Parte[]];

const SVG_NS = "http://www.w3.org/2000/svg";

const linha = (d: string): Parte => ["path", { d }];
/** Forma cheia (sem traço): o miolo do broadcast, o coração, as bolinhas do gamepad. */
const cheio = (tag: "path" | "circle", atributos: Atributos): Parte => [tag, { ...atributos, fill: "currentColor", stroke: "none" }];
const alto = "M4 18 C5 14 4 5 12 4 C20 5 19 14 20 18 Z";
const caixaDoAlto = "M4 9 H8 L13 5 V19 L8 15 H4 Z";

export const ICONES = {
  inicio: [linha("M3 11 L12 3 L21 11"), linha("M5 10 V21 H10 V15 H14 V21 H19 V10")],
  cinema: [
    ["rect", { x: 3, y: 4, width: 18, height: 16 }], linha("M7 4 V20"), linha("M17 4 V20"),
    linha("M3 8 H7 M17 8 H21 M3 12 H7 M17 12 H21 M3 16 H7 M17 16 H21"),
  ],
  transmitir: [
    cheio("circle", { cx: 12, cy: 12, r: 2 }),
    linha("M15.44 7.09 A6 6 0 0 1 15.44 16.91"), linha("M8.56 16.91 A6 6 0 0 1 8.56 7.09"),
    linha("M17.74 3.81 A10 10 0 0 1 17.74 20.19"), linha("M6.26 20.19 A10 10 0 0 1 6.26 3.81"),
  ],
  ajustes: [
    linha("M3 6 H12.5 M17.5 6 H21"), ["circle", { cx: 15, cy: 6, r: 2.5 }],
    linha("M3 12 H5.5 M10.5 12 H21"), ["circle", { cx: 8, cy: 12, r: 2.5 }],
    linha("M3 18 H10.5 M15.5 18 H21"), ["circle", { cx: 13, cy: 18, r: 2.5 }],
  ],
  cadeado: [["rect", { x: 5, y: 11, width: 14, height: 10 }], linha("M8 9 A4 5 0 0 1 16 9"), linha("M8 9 V11 M16 9 V11"), cheio("circle", { cx: 12, cy: 16, r: 1.5 })],
  problema: [linha("M5 3 V22"), linha("M5 4 H20 L17 9 L20 14 H5")],
  atualizar: [linha("M18.93 16 A8 8 0 1 1 18.93 8"), linha("M20.1 3.6 L18.9 8 L14.6 6.8")],
  ok: [linha("M4 12 L10 18 L20 5")],
  enviar: [linha("M12 16 V4"), linha("M7 9 L12 4 L17 9"), linha("M5 14 V20 H19 V14")],
  pasta: [linha("M3 6 H9 L11 8.5 H21 V19 H3 Z"), linha("M12 11.5 V16"), linha("M9.5 14 L12 16.5 L14.5 14")],
  grupos: [
    ["circle", { cx: 7.5, cy: 8, r: 3.5 }], linha("M2 20 A5.5 6 0 0 1 13 20"),
    ["circle", { cx: 17, cy: 8, r: 3 }], linha("M14.5 19 A4 4.5 0 0 1 22.5 19"),
  ],
  pessoa: [["circle", { cx: 12, cy: 8, r: 4 }], linha("M4 21 A8 7 0 0 1 20 21")],
  novidades: [linha("M10 5 L12 11 L18 13 L12 15 L10 21 L8 15 L2 13 L8 11 Z"), linha("M19 2.5 V7.5"), linha("M16.5 5 H21.5")],
  coracao: [cheio("path", { d: "M12 20.5 C12 20.5 3 14.5 3 8.5 C3 5.5 5.4 3.5 8 3.5 C9.7 3.5 11.2 4.4 12 5.8 C12.8 4.4 14.3 3.5 16 3.5 C18.6 3.5 21 5.5 21 8.5 C21 14.5 12 20.5 12 20.5 Z" })],
  agulha: [linha("M3 21 L14 10"), linha("M14 10 C13.5 8 16.5 4 19 3.5 C21.5 3.5 21 6.5 19 8 C17.5 9.5 15 10.5 14 10 Z"), linha("M19.5 8 C22 11 21 14 17.5 14.5 C13.5 15 11.5 17.5 13.5 19.5 C15 21 18 21 21 19")], // o Ateliê da Mumu (spec 057): a agulha e o fio
  estrela: [linha("M12 3.5 L14.6 9 L20.5 9.7 L16.1 13.8 L17.3 19.7 L12 16.8 L6.7 19.7 L7.9 13.8 L3.5 9.7 L9.4 9 Z")], // o "Destaque" do fichário (a fatia do perfil o liga)
  link: [linha("M10 14 A4.2 4.2 0 0 0 16 14 L19.5 10.5 A4.2 4.2 0 0 0 13.5 4.5 L12 6"), linha("M14 10 A4.2 4.2 0 0 0 8 10 L4.5 13.5 A4.2 4.2 0 0 0 10.5 19.5 L12 18")],
  linkExterno: [linha("M14 4 H20 V10"), linha("M20 4 L11 13"), linha("M10 6 H5 L4 7 V19 L5 20 H17 L18 19 V14")],
  falha: [linha("M6 6 L18 18 M18 6 L6 18")],
  pendente: [["circle", { cx: 12, cy: 12, r: 7 }]],
  sino: [linha(alto), linha("M15 20 A3 2 0 0 1 9 20")],
  sinoMudo: [linha(alto), linha("M15 20 A3 2 0 0 1 9 20"), linha("M3 3 L21 21")],
  controle: [
    ["rect", { x: 3, y: 7, width: 18, height: 11, rx: 5 }], linha("M7 12.5 H11 M9 10.5 V14.5"),
    cheio("circle", { cx: 15.2, cy: 11.7, r: 1.2 }), cheio("circle", { cx: 18, cy: 14.2, r: 1.2 }),
  ],
  reagir: [linha("M4 4 H20 V17 H11 L6 21 V17 H4 Z"), linha("M8.5 11.5 C10.5 14 13.5 14 15.5 11.5"), cheio("circle", { cx: 9, cy: 8.5, r: 1.1 }), cheio("circle", { cx: 15, cy: 8.5, r: 1.1 })],
  mandar: [linha("M3 11 L21 3 L14 21 L11 13.5 Z"), linha("M11 13.5 L21 3")],
  olhoCortado: [["ellipse", { cx: 12, cy: 12, rx: 9.5, ry: 5 }], cheio("circle", { cx: 12, cy: 12, r: 2.5 }), linha("M4 20 L20 4")],
  olho: [["ellipse", { cx: 12, cy: 12, rx: 9.5, ry: 5 }], cheio("circle", { cx: 12, cy: 12, r: 2.5 })],
  escudo: [linha("M12 3 L20 6 V12 L12 21 L4 12 V6 Z"), linha("M8.5 12 L11 14.5 L15.5 9.5")],
  som: [linha(caixaDoAlto), linha("M16 8.8 A4.6 4.6 0 0 1 16 15.2"), linha("M18.4 5.9 A8.6 8.6 0 0 1 18.4 18.1")],
  semSom: [linha(caixaDoAlto), linha("M16 9 L21 15 M21 9 L16 15")],
  aviso: [linha("M12 3 L22 20 H2 Z"), linha("M12 9 V14"), linha("M12 17 V17.5")],
  mais: [cheio("circle", { cx: 5, cy: 12, r: 1.6 }), cheio("circle", { cx: 12, cy: 12, r: 1.6 }), cheio("circle", { cx: 19, cy: 12, r: 1.6 })],
  somar: [linha("M12 5 V19 M5 12 H19")],
  menos: [linha("M5 12 H19")], // o "+" do zoom vira "−" quando ampliado
  atividade: [linha("M2 12 H7 L10 5 L14 19 L17 12 H22")],
  relogio: [["circle", { cx: 12, cy: 12, r: 8.5 }], linha("M12 7.5 V12 L15.5 14")],
  voltar: [linha("M11 5 L4 12 L11 19"), linha("M4 12 H21")],
  setaBaixo: [linha("M5 9 L12 16 L19 9")],
  setaDireita: [linha("M9 5 L16 12 L9 19")],
  setaEsquerda: [linha("M15 5 L8 12 L15 19")],
  insignias: [["g", { transform: "rotate(-8 12 12)" }, [["rect", { x: 6, y: 3, width: 12, height: 18, rx: 3 }], ["circle", { cx: 12, cy: 10.5, r: 2.5 }]]]],
  leve: [linha("M5 19 C4 11 9 5 20 4 C20 14 15 20 5 19 Z"), linha("M5 19 L13 11")], // a folha: o modo leve das cartas (menos efeito, mais sossego)
  fecharLivro: [["rect", { x: 5, y: 3, width: 14, height: 18, rx: 2 }], linha("M9 3 V21"), linha("M12.5 10 H16")], // o fichário fechado: capa com lombada e uma gravação
  engrenagem: [linha("M10.67 2.09 H13.33 L13.83 4.62 A7.6 7.6 0 0 1 15.92 5.49 L18.07 4.05 L19.95 5.93 L18.51 8.08 A7.6 7.6 0 0 1 19.38 10.17 L21.91 10.67 V13.33 L19.38 13.83 A7.6 7.6 0 0 1 18.51 15.92 L19.95 18.07 L18.07 19.95 L15.92 18.51 A7.6 7.6 0 0 1 13.83 19.38 L13.33 21.91 H10.67 L10.17 19.38 A7.6 7.6 0 0 1 8.08 18.51 L5.93 19.95 L4.05 18.07 L5.49 15.92 A7.6 7.6 0 0 1 4.62 13.83 L2.09 13.33 V10.67 L4.62 10.17 A7.6 7.6 0 0 1 5.49 8.08 L4.05 5.93 L5.93 4.05 L8.08 5.49 A7.6 7.6 0 0 1 10.17 4.62 Z"), ["circle", { cx: 12, cy: 12, r: 3.2 }]], // configurações: oito dentes largos, legíveis a 20 px
  livroAberto: [linha("M3 5.5 C6 4.6 9.2 4.8 12 6.6 C14.8 4.8 18 4.6 21 5.5 V18.6 C18 17.7 14.8 17.9 12 19.7 C9.2 17.9 6 17.7 3 18.6 Z"), linha("M12 6.6 V19.7")], // abrir o fichário
  lupa: [["circle", { cx: 10.5, cy: 10.5, r: 6.5 }], linha("M15.4 15.4 L20.5 20.5"), linha("M10.5 8 V13 M8 10.5 H13")], // ver de perto / ampliar (o "+" solto lia como "adicionar")
  lupaMenos: [["circle", { cx: 10.5, cy: 10.5, r: 6.5 }], linha("M15.4 15.4 L20.5 20.5"), linha("M8 10.5 H13")],
  cracha: [["rect", { x: 3, y: 6, width: 18, height: 12, rx: 3 }], ["rect", { x: 6, y: 9, width: 4.5, height: 6, rx: 1.2 }], linha("M13.5 10.5 H18 M13.5 13.5 H16.5")], // usar no nome: a plaquinha com a insígnia ao lado
  moldura: [["rect", { x: 3.5, y: 3.5, width: 17, height: 17, rx: 2.5 }], ["rect", { x: 7.5, y: 7.5, width: 9, height: 9, rx: 1 }], linha("M3.5 3.5 L7.5 7.5 M20.5 3.5 L16.5 7.5 M3.5 20.5 L7.5 16.5 M20.5 20.5 L16.5 16.5")], // moldura com cantoneiras
  telaCheia: [linha("M4 9 V4 H9"), linha("M15 4 H20 V9"), linha("M20 15 V20 H15"), linha("M9 20 H4 V15")],
  janela: [["rect", { x: 3, y: 4, width: 18, height: 14 }], linha("M3 8 H21")],
  monitor: [["rect", { x: 3, y: 4, width: 18, height: 14 }], linha("M12 18 V21 M8 21 H16")],
  celular: [["rect", { x: 6, y: 2.5, width: 12, height: 19, rx: 2 }], linha("M10.5 18.5 H13.5")],
  globo: [["circle", { cx: 12, cy: 12, r: 9 }], linha("M3 12 H21"), linha("M12 3 C7 8 7 16 12 21"), linha("M12 3 C17 8 17 16 12 21")],
} as const satisfies Record<string, readonly Parte[]>;

export type NomeDeIcone = keyof typeof ICONES;

function montar(parte: Parte): SVGElement {
  const [tag, atributos, filhos] = parte;
  const no = document.createElementNS(SVG_NS, tag);
  for (const [chave, valor] of Object.entries(atributos)) no.setAttribute(chave, String(valor));
  if (filhos) no.append(...filhos.map(montar));
  return no;
}

/** Ícone decorativo (aria-hidden): o rótulo vem do botão que o contém. Cor = `currentColor`; o tamanho vem do CSS (`.icone`) ou do argumento. */
export function icone(nome: NomeDeIcone, lado?: number): SVGSVGElement {
  const svg = document.createElementNS(SVG_NS, "svg");
  svg.setAttribute("viewBox", "0 0 24 24");
  svg.setAttribute("fill", "none");
  svg.setAttribute("stroke", "currentColor");
  svg.setAttribute("stroke-width", "1.6");
  svg.setAttribute("stroke-linecap", "round");
  svg.setAttribute("stroke-linejoin", "round");
  svg.setAttribute("aria-hidden", "true");
  svg.setAttribute("focusable", "false");
  svg.classList.add("icone");
  if (lado !== undefined) { svg.setAttribute("width", String(lado)); svg.setAttribute("height", String(lado)); }
  svg.append(...(ICONES[nome] as readonly Parte[]).map(montar));
  return svg;
}
