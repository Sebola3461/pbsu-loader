using UnityEngine;

namespace PBSLoaderCommonUtils.Partida
{
    /// <summary>
    /// Mensagem com a tecla de interagir, presa num ponto do mundo, para quem está a pé (ver <see cref="AndarAPe.Offer"/>).
    /// </summary>
    /// <param name="WorldAnchor">Ponto do mundo onde a mensagem aparece.</param>
    /// <param name="Text">O que a tecla faz.</param>
    /// <param name="Detail">Segunda linha, ou null.</param>
    /// <param name="Progress">De 0 a 1, para ações de segurar; 0 não desenha a barra.</param>
    /// <param name="ShowKey">false quando a ação não está disponível: a mensagem aparece sem a tecla.</param>
    public readonly record struct WalkPrompt(Vector3 WorldAnchor, string Text, string Detail = null, float Progress = 0f, bool ShowKey = true);
}
