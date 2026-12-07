// expect: 300000
import Ashes.Collection.Map.MapTree
type Ty =
    | TInt
    | TVar(Int)
    | TList(Ty)

let lookupOr (key: Int) (table: MapTree(Int, Ty)) (fallback: Ty) =
    match Ashes.Collection.Map.getInt(key)(table) with
        | Some(found) -> found
        | None -> fallback

let freshTable (n: Int) = Ashes.Collection.Map.setInt(n)(TList(TList(TVar(n))))(Ashes.Collection.Map.empty)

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
    (let part =
        lookupOr(n)(freshTable(n))(TInt)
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
