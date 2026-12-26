// O lado de DOM do `foto-web.ts`: escolher o arquivo e desenhar no canvas.

import type { AbrirImagem } from "./foto-web";

/** O fundo das transparências no JPEG, o mesmo do app (FotoDePerfil.cs). */
const FUNDO = "#2B2D31";

export const abrirImagemDoNavegador: AbrirImagem = async (arquivo) => {
  const bitmap = await createImageBitmap(arquivo, { imageOrientation: "from-image" });
  return {
    largura: bitmap.width,
    altura: bitmap.height,
    async desenhar(r, tipo, qualidade) {
      const tela = document.createElement("canvas");
      tela.width = tela.height = r.saida;
      const c = tela.getContext("2d");
      if (c === null) throw new Error("canvas indisponível");
      if (tipo === "image/jpeg") { c.fillStyle = FUNDO; c.fillRect(0, 0, r.saida, r.saida); }
      c.imageSmoothingQuality = "high";
      c.drawImage(bitmap, r.x, r.y, r.lado, r.lado, 0, 0, r.saida, r.saida);
      return new Promise<Blob>((resolver, rejeitar) => tela.toBlob((b) => (b ? resolver(b) : rejeitar(new Error("canvas sem imagem"))), tipo, qualidade));
    },
    fechar: () => bitmap.close(),
  };
};

/** Abre a escolha de arquivo (precisa sair de um clique); `null` se a pessoa desistir. */
export function escolherImagem(): Promise<Blob | null> {
  return new Promise((resolver) => {
    const campo = document.createElement("input");
    campo.type = "file";
    campo.accept = "image/jpeg,image/png,image/webp,image/gif,image/bmp";
    campo.addEventListener("change", () => resolver(campo.files?.[0] ?? null), { once: true });
    campo.addEventListener("cancel", () => resolver(null), { once: true });
    campo.click();
  });
}
