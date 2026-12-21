<#
  Predicados de ACL de comprobar-carpeta.ps1, separados para poder probarlos.
  Constantes de .NET (no máscaras mágicas):
    PropagationFlags.None = 0, NoPropagateInherit = 1, InheritOnly = 2.
#>

# ¿La regla se aplica AL PROPIO objeto? Una regla «solo herencia» (InheritOnly) no concede acceso al objeto:
# solo a sus hijos, que el script revisa por separado. NoPropagateInherit sí se aplica al objeto.
function Regla-AplicaAlObjeto {
    param($PropagationFlags)
    $soloHerencia = [int][System.Security.AccessControl.PropagationFlags]::InheritOnly
    return ((([int]$PropagationFlags) -band $soloHerencia) -eq 0)
}
