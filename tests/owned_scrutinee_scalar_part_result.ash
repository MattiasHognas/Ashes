// expect: 5000050000
import Ashes.Collection.Map.MapTree
let lookupOr (key: Int) (table: MapTree(Int, Int)) =
    match Ashes.Collection.Map.getInt(key)(table) with
        | Some(found) -> found
        | None -> 0

let freshTable (n: Int) = Ashes.Collection.Map.setInt(n)(n)(Ashes.Collection.Map.empty)

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        loop(n - 1)(acc + lookupOr(n)(freshTable(n)))

0
|> loop(100000)
|> Ashes.Text.fromInt
|> Ashes.IO.print
