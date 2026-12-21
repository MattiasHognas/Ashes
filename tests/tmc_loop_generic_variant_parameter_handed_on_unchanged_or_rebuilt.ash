// expect: 1000 0:2 1:2 2:0 3:0 0:2
// The self-hosted compiler's shape: a tail-modulo-cons loop hands its generic variant parameter on unchanged on one arm and as `Some(reaches)` on the other; the cells hold fresh lists, read after 1,000 further allocations.
let compute (temps: List(Int)) =
    Ashes.Collection.List.map(given (t) ->
        if t > 1
        then Some([t, t + 1])
        else None)(temps)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)([n] :: acc)

let recursive reaching slot ordinal (reaches: List(Maybe(List(Int)))) =
    match reaches with
        | [] -> []
        | Some(slots) :: rest ->
            if Ashes.Collection.List.length(slots) > slot
            then ordinal :: reaching(slot)(ordinal + 1)(rest)
            else reaching(slot)(ordinal + 1)(rest)
        | None :: rest -> reaching(slot)(ordinal + 1)(rest)

let recursive factsOf (drops: List(Int)) (temps: List(Int)) (known: Maybe(List(Maybe(List(Int))))) =
    match drops with
        | [] -> []
        | slot :: rest ->
            if slot == 2
            then (slot, []) :: factsOf(rest)(temps)(known)
            else
                let reaches =
                    match known with
                        | Some(found) -> found
                        | None -> compute(slot :: temps)
                in (slot, reaching(slot)(0)(reaches)) :: factsOf(rest)(temps)(Some(reaches))

let facts = factsOf([0, 1, 2, 3, 0])([1, 2, 3])(None)

let noise = churn(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + " " + Ashes.Collection.List.foldLeft(given (s) ->
    given (f) ->
        match f with
            | (a, b) ->
                s + Ashes.Text.fromInt(a) + ":" + Ashes.Text.fromInt(Ashes.Collection.List.length(b)) + " ")("")(facts))
