// expect: 1000 6=k4k1k2 5=k4k1k2 4=k4k1k2
// A loop's let joins a retained part of its parameter with a fresh call result, and a callee keeps the let inside a record it returns; the records are read after 1,000 further allocations.
type Kept =
    | slot: Int
    | names: List(Str)

let compute (temps: List(Int)) =
    Ashes.Collection.List.map(given (t) -> "k" + Ashes.Text.fromInt(t))(temps)

let keep (slot: Int) (names: List(Str)) = Kept(slot = slot, names = names)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive collect (drops: List(Int)) (temps: List(Int)) (known: Maybe(List(Str))) (kept: List(Kept)) =
    match drops with
        | [] -> kept
        | slot :: rest ->
            let reaches =
                match known with
                    | Some(found) -> found
                    | None -> compute(slot :: temps)
            in collect(rest)(temps)(Some(reaches))(keep(slot)(reaches) :: kept)

let kept = collect([4, 5, 6])([1, 2])(None)([])

let noise = churn(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + Ashes.Collection.List.foldLeft(given (s) ->
    given (k: Kept) ->
        s + " " + Ashes.Text.fromInt(k.slot) + "=" + Ashes.Collection.List.foldLeft(given (a) ->
            given (n) -> a + n)("")(k.names))("")(kept))
