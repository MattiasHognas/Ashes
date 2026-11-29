// Map.foldLeft threading a record of maps through a partially applied step: the record the step
// replaces is released by the step's final stage.
// expect: 1198
import Ashes.Collection.Map.MapTree
type Settlement =
    | settled: MapTree(Int, Int)
    | pending: MapTree(Int, List(Int))
    | changed: Bool

let settleEntry (offset: Int) (weighed: Settlement) (variable: Int) (arguments: List(Int)) =
    match arguments with
        | [] -> weighed
        | first :: _ -> weighed with settled = Ashes.Collection.Map.setInt(variable)(first + offset)(weighed.settled), changed = true

let recursive seed (n: Int) (pending: MapTree(Int, List(Int))) =
    match n with
        | 0 -> pending
        | _ ->
            pending
            |> Ashes.Collection.Map.setInt(n)([n % 7, n % 5])
            |> seed(n - 1)

let start = Settlement(settled = Ashes.Collection.Map.empty, pending = seed(200)(Ashes.Collection.Map.empty), changed = false)

let round =
    Ashes.Collection.Map.foldLeft(settleEntry(3))((start with changed = false))(start.pending)

round.settled
|> Ashes.Collection.Map.foldLeft(given (t) ->
    given (_k) ->
        given (v) -> t + v)(0)
|> Ashes.Text.fromInt
|> Ashes.IO.print
