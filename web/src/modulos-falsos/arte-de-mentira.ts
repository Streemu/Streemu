// Um desenho simples no lugar da arte que o app manda (os PNG do app não entram no pacote da página).

export function arteDeMentira(largura: number, altura: number): string {
  const svg = `<svg xmlns="http://www.w3.org/2000/svg" width="${largura}" height="${altura}" viewBox="0 0 ${largura} ${altura}">`
    + `<rect width="100%" height="100%" rx="24" fill="#4C255F"/><circle cx="${largura / 2}" cy="${altura / 2}" r="${Math.min(largura, altura) / 4}" fill="#C09CD0"/></svg>`;
  return "data:image/svg+xml;charset=utf-8," + encodeURIComponent(svg);
}
