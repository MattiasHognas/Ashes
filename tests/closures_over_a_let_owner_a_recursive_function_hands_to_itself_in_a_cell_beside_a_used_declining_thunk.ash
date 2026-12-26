// expect: used0 1000 |0:--r2r3 1:--r2r3 2:--r2r3 |0:--r2r3 1:--r2r3 |0:-+-r2r3 1:-+-r2r3 | 0,8,16,9890
// A recursive function returns closures over a list it computes, and hands the list to itself in
// a cell. Each closure holds an arena copy, so the list is released at the end of its let; `named`
// binds the self call's result first, `parts` captures the matched pieces. All are called
// after a thousand further allocations, for recursions of zero, one, two and many steps.
// The declining helper, making a closure of the same type, is used: its result is printed first.
let thunk f x =
    given (u: Int) -> f(x) + Ashes.Text.fromInt(u)

let usedThunk =
    thunk(given (s: Str) -> s + "d")("use")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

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

let label (n: Int) = Ashes.Text.fromInt(n) + ":"

let recursive facts (drops: List(Int)) (known: Maybe(List(Maybe(Str)))) =
    match drops with
        | [] -> []
        | slot :: rest ->
            let reaches =
                match known with
                    | Some(found) -> found
                    | None -> compute([0, 1, 2, 3])
            in
                (given (u: Int) -> label(slot + u) + names(reaches)) :: facts(rest)(Some(reaches))

let recursive named (drops: List(Int)) (known: Maybe(List(Maybe(Str)))) =
    match drops with
        | slot :: rest ->
            let reaches =
                match known with
                    | Some(found) -> found
                    | None -> compute([0, 1, 2, 3])
            in
                let others = named(rest)(Some(reaches))
                in
                    (given (u: Int) -> label(slot + u) + names(reaches)) :: others
        | [] -> []

let recursive parts (drops: List(Int)) (known: Maybe(List(Maybe(Str)))) =
    match drops with
        | slot :: rest ->
            let reaches =
                match known with
                    | Some(found) -> found
                    | None -> compute([0, 1, 2, 3])
            in
                match reaches with
                    | first :: more ->
                        (given (u: Int) -> label(slot + u) + names([first]) + "+" + names(more)) :: parts(rest)(Some(reaches))
                    | [] -> []
        | [] -> []

let show (fs: List(Int -> Str)) =
    Ashes.Collection.List.foldLeft(given (s) ->
        given (f) -> s + f(0) + " ")("|")(fs)

let recursive steps n acc =
    if n == 0
    then acc
    else steps(n - 1)(n - 1 :: acc)

let recursive size (fs: List(Int -> Str)) (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest ->
            size(rest)(acc + Ashes.Text.byteLength(f(0)))

let many n =
    0
    |> size(facts(steps(n)([]))(None))
    |> Ashes.Text.fromInt

let first = facts([0, 1, 2])(None)

let second = named([0, 1])(None)

let third = parts([0, 1])(None)

let noise = churn(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + " " + show(first) + show(second) + show(third) + "| " + many(0) + "," + many(1) + "," + many(2) + "," + many(1000))
