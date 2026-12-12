import {
  MENSAGEM_SOLTAR_TUDO,
  mensagemBotao,
  mensagemMover,
  mensagensRoda,
  mensagemTecla,
  pontoNoVideo,
} from './entrada-remota';

describe('entrada remota', () => {
  const caixa = { left: 100, top: 50, width: 1000, height: 1000 };

  it('converte o ponteiro para 0–1 sobre a imagem, descontando as faixas pretas do object-fit: contain', () => {
    // 1920x1080 numa caixa 1000x1000: imagem de 1000x562,5 centralizada (faixas de 218,75 em cima e embaixo).
    expect(pontoNoVideo(600, 550, caixa, 1920, 1080)).toEqual({ x: 0.5, y: 0.5, dentro: true });
    expect(pontoNoVideo(100, 268.75, caixa, 1920, 1080)).toEqual({ x: 0, y: 0, dentro: true });
    expect(pontoNoVideo(1100, 831.25, caixa, 1920, 1080)).toEqual({ x: 1, y: 1, dentro: true });

    // Na faixa preta de cima: fora da imagem, preso na borda.
    expect(pontoNoVideo(600, 100, caixa, 1920, 1080)).toEqual({ x: 0.5, y: 0, dentro: false });
    // Tela em pé (faixas dos lados).
    expect(pontoNoVideo(150, 550, caixa, 1080, 1920)).toEqual({ x: 0, y: 0.5, dentro: false });
    expect(pontoNoVideo(600, 550, caixa, 1080, 1920)).toEqual({ x: 0.5, y: 0.5, dentro: true });
  });

  it('sem imagem ou sem tamanho não há ponto', () => {
    expect(pontoNoVideo(10, 10, caixa, 0, 0)).toBeNull();
    expect(pontoNoVideo(10, 10, { left: 0, top: 0, width: 0, height: 0 }, 1920, 1080)).toBeNull();
  });

  it('monta as mensagens do protocolo do agente', () => {
    const p = { x: 0.25, y: 0.75, dentro: true };
    expect(JSON.parse(mensagemMover(p))).toEqual({ t: 'm', x: 0.25, y: 0.75 });
    expect(JSON.parse(mensagemBotao(2, true, p)!)).toEqual({ t: 'b', b: 2, d: true, x: 0.25, y: 0.75 });
    expect(mensagemBotao(3, true, p)).toBeNull(); // botões laterais (voltar/avançar) ficam de fora
    expect(JSON.parse(mensagemTecla('KeyA', false)!)).toEqual({ t: 'k', c: 'KeyA', d: false });
    expect(mensagemTecla('', true)).toBeNull(); // tecla sem código físico (ex.: algumas virtuais)
    expect(JSON.parse(MENSAGEM_SOLTAR_TUDO)).toEqual({ t: 'r' });
  });

  it('roda: sinal invertido na vertical (Windows: positivo = para cima), limite de ±1200 e zero não vai', () => {
    const json = (m: string[]) => m.map((x) => JSON.parse(x));
    expect(json(mensagensRoda(0, 100, 0))).toEqual([{ t: 'w', d: -120, h: false }]); // 100 px para baixo = 1 clique
    expect(json(mensagensRoda(0, -3, 1))).toEqual([{ t: 'w', d: 120, h: false }]); // 3 linhas para cima
    expect(json(mensagensRoda(50, 0, 0))).toEqual([{ t: 'w', d: 60, h: true }]); // horizontal: mesmo sinal
    expect(json(mensagensRoda(0, 99999, 0))).toEqual([{ t: 'w', d: -1200, h: false }]);
    expect(mensagensRoda(0, 0.2, 0)).toEqual([]);
    expect(mensagensRoda(-0, 0, 0)).toEqual([]);
  });
});
