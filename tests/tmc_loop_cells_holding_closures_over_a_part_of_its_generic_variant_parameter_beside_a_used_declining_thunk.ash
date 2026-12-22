// expect: 42 1000 10--r2r3 11--r2r3 12--r2r3
// A tail-modulo-cons loop whose cells hold closures capturing `reaches`, a part of its generic variant parameter on later iterations, beside a used declining helper thunk; the closures are called after 1,000 further allocations.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (n: Int) -> n + 1)(41)

let compute (temps: List(Int)) =
    Ashes.Collection.List.map(given (t) ->
        if t > 1
        then Some("r" + Ashes.Text.fromInt(t))
        else None)(temps)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive names (reaches: List(Maybe(Str))) =
    match reaches with
        | [] -> ""
        | Some(name) :: rest -> name + names(rest)
        | None :: rest -> "-" + names(rest)

let recursive factsOf (drops: List(Int)) (temps: List(Int)) (known: Maybe(List(Maybe(Str)))) =
    match drops with
        | [] -> []
        | slot :: rest ->
            let reaches =
                match known with
                    | Some(found) -> found
                    | None -> compute(slot :: temps)
            in
                (given (u: Int) -> Ashes.Text.fromInt(slot + u) + names(reaches)) :: factsOf(rest)(temps)(Some(reaches))

let facts = factsOf([0, 1, 2])([1, 2, 3])(None)

let noise = churn(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(usedThunk(0)) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + " " + Ashes.Collection.List.foldLeft(given (s) ->
    given (f) -> s + f(10) + " ")("")(facts))
