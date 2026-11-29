// A Map.foldLeft whose step rebuilds the map: the caller hands the start map over in the owned
// mode, so each accumulator the step replaces is released by the step's final stage.
// expect: 600
import Ashes.Collection.Map.MapTree
let step (acc: MapTree(Int, List(Int))) (key: Int) (value: List(Int)) = Ashes.Collection.Map.setInt(key)(0 :: value)(acc)

let recursive seed n (pending: MapTree(Int, List(Int))) =
    match n with
        | 0 -> pending
        | _ ->
            pending
            |> Ashes.Collection.Map.setInt(n)([n % 7, n % 5])
            |> seed(n - 1)

let start = seed(200)(Ashes.Collection.Map.empty)

let final = Ashes.Collection.Map.foldLeft(step)(Ashes.Collection.Map.empty)(start)

final
|> Ashes.Collection.Map.foldLeft(given (total) ->
    given (_key) ->
        given (value) -> total + Ashes.Collection.List.length(value))(0)
|> Ashes.Text.fromInt
|> Ashes.IO.print
