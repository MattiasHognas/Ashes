// expect: 300000
import Ashes.Collection.Map.MapTree
type Ty =
    | TInt
    | TVar(Int)
    | TList(Ty)

let partOr (held: Maybe(Ty)) (fallback: Ty) =
    match held with
        | Some(found) -> found
        | None -> fallback

let recursive churn (n: Int) (acc: List(Ty)) =
    if n == 0
    then acc
    else churn(n - 1)(TList(TVar(n)) :: acc)

let recursive depth (t: Ty) =
    match t with
        | TList(inner) -> 1 + depth(inner)
        | TVar(_) -> 1
        | TInt -> 0

let probe (n: Int) =
    (let held =
        Ashes.Collection.Map.empty
        |> Ashes.Collection.Map.setInt(n)(TList(TList(TVar(n))))
        |> Ashes.Collection.Map.getInt(n)
    in
        let part = partOr(held)(TInt)
        in
            let noise = churn(1000)([])
            in depth(part) + Ashes.Collection.List.length(noise) - 1000)

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else loop(n - 1)(acc + probe(n))

0
|> loop(100000)
|> Ashes.Text.fromInt
|> Ashes.IO.print
