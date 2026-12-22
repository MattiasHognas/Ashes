// expect: 7:2,3:1 201006
// `Ashes.Collection.Map.toList` inside a helper called in a loop: the element specialization of
// `toList` calls the generic `foldLeft` it captured, whose final stage carries no result bits even
// though it hands the counted list of tuples over owned. The forwarded-result read took the clear
// bits for a borrowed result and retained the list again, leaking it once per call (4,998 cells live
// at exit for 1,000 calls). Called 0, 1, 2 and 100,000 times; the kept list is read after 1,000
// further allocations.
import Ashes.Collection.Map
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

Ashes.IO.print(rendered + " " + Ashes.Text.fromInt(total + burned))
