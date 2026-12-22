// expect: 5 7:2,3:1 201006
// The map's list read by a helper called in a loop, beside a used declining thunk.
import Ashes.Collection.Map
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive anyVisited (sources: List(Int)) (visited: MapTree(Int, Bool)) =
    match sources with
        | [] -> false
        | source :: rest ->
            match Ashes.Collection.Map.getInt(source)(visited) with
                | Some(_seen) -> true
                | None -> anyVisited(rest)(visited)

let recursive slotsStoringVisited (stores: List((Int, List(Int)))) (visited: MapTree(Int, Bool)) (slots: List(Int)) =
    match stores with
        | [] -> slots
        | (slot, sources) :: rest ->
            if anyVisited(sources)(visited)
            then slotsStoringVisited(rest)(visited)(slot :: slots)
            else slotsStoringVisited(rest)(visited)(slots)

let reaching (n: Int) =
    (let stores =
        Ashes.Collection.Map.empty
        |> Ashes.Collection.Map.setInt(1)([2])
        |> Ashes.Collection.Map.setInt(n)([1, 3])
    in
        let visited = Ashes.Collection.Map.empty |> Ashes.Collection.Map.setInt(3)(true)
        in
            [n] |> slotsStoringVisited(Ashes.Collection.Map.toList(stores))(visited))

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        loop(n - 1)(acc + Ashes.Collection.List.length(reaching(n)))

let kept =
    Ashes.Collection.Map.empty
    |> Ashes.Collection.Map.setInt(7)(2)
    |> Ashes.Collection.Map.setInt(3)(1)
    |> Ashes.Collection.Map.toList

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let burned =
    []
    |> burn(1000)
    |> Ashes.Collection.List.length

let total = loop(0)(0) + loop(1)(0) + loop(2)(0) + loop(100000)(0)

let rendered =
    kept
    |> Ashes.Collection.List.map(given (entry) ->
        match entry with
            | (key, value) -> Ashes.Text.fromInt(key) + ":" + Ashes.Text.fromInt(value))
    |> Ashes.Text.join(",")

Ashes.IO.print(Ashes.Text.fromInt(0
|> usedThunk
|> Ashes.Text.length) + " " + rendered + " " + Ashes.Text.fromInt(total + burned))
