// expect: used! 1000 6001 9004022
// A loop's list parameter is replaced by the value of a let that picks, arm by arm, a call's
// result or the parameter itself; the result is read after 1,000 further allocations.
// Beside a used generic thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let compute (temps: List(Int)) =
    Ashes.Collection.List.map(given (t) ->
        if t > 1
        then Some([t, t + 1])
        else None)(temps)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)([n] :: acc)

let recursive range n acc =
    if n == 0
    then acc
    else range(n - 1)(n :: acc)

let recursive total (reaches: List(Maybe(List(Int)))) =
    match reaches with
        | [] -> 0
        | Some(slots) :: rest ->
            Ashes.Collection.List.foldLeft(given (a) ->
                given (b) -> a + b)(0)(slots) + total(rest)
        | None :: rest -> 1000 + total(rest)

let recursive factsOf (drops: List(Int)) (temps: List(Int)) (known: List(Maybe(List(Int)))) acc =
    match drops with
        | [] -> (known, acc)
        | slot :: rest ->
            let reaches =
                match known with
                    | [] -> compute(slot :: temps)
                    | _ ->
                        if slot % 3 == 0
                        then compute([slot])
                        else known
            in factsOf(rest)(temps)(reaches)(total(reaches) + acc)

let result =
    factsOf(range(3000)([]))([1, 2, 3])([])(0)

let noise = churn(1000)([])

match result with
    | (k, a) ->
        Ashes.IO.print(Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + " " + Ashes.Text.fromInt(total(k)) + " " + Ashes.Text.fromInt(a))
