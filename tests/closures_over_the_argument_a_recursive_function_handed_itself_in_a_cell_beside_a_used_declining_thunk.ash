// expect: used0 1000 |0:--r2r3 k:--r2r3 |0:none 1:--r2r3 2:--r2r3 |0:--r2r3! 1:--r2r3! |0:-r2r3 1:-r2r3 0:-r2r3 | 0/0,6/9,14/18,9888/10890
// A recursive function computes a list and hands it to itself in a cell, and a closure it returns
// reads that argument: in the last step of `lastly`, in every step of `keeps`, through a partial
// application in `asked`; the closures of `said` read the list through another closure. The result
// is counted and its closures own what they captured, so the list is released at the end of its let
// and lives on through the closures, which are called after a thousand further allocations.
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

let recursive lastly (drops: List(Int)) (known: Maybe(List(Maybe(Str)))) =
    match drops with
        | slot :: rest ->
            let reaches =
                match known with
                    | Some(found) -> found
                    | None -> compute([0, 1, 2, 3])
            in
                (given (u: Int) -> label(slot + u) + names(reaches)) :: lastly(rest)(Some(reaches))
        | [] ->
            match known with
                | Some(first :: more) ->
                    [given (_u: Int) -> "k:" + names([first]) + names(more)]
                | _ -> []

let recursive keeps (drops: List(Int)) (known: Maybe(List(Maybe(Str)))) =
    match drops with
        | [] -> []
        | slot :: rest ->
            let reaches =
                match known with
                    | Some(found) -> found
                    | None -> compute([0, 1, 2, 3])
            in
                (given (u: Int) ->
                    match known with
                        | Some(kept) -> label(slot + u) + names(kept)
                        | None -> label(slot + u) + "none") :: keeps(rest)(Some(reaches))

let show (fs: List(Int -> Str)) =
    Ashes.Collection.List.foldLeft(given (s) ->
        given (f) -> s + f(0) + " ")("|")(fs)

let recursive said (drops: List(Int)) (known: Maybe(List(Maybe(Str)))) =
    match drops with
        | slot :: rest ->
            let reaches =
                match known with
                    | Some(found) -> found
                    | None -> compute([0, 1, 2, 3])
            in
                let say =
                    given (u: Int) -> label(slot + u) + names(reaches)
                in
                    (given (u: Int) -> say(u) + "!") :: said(rest)(Some(reaches))
        | [] -> []

let sayer (known: Maybe(List(Maybe(Str)))) (u: Int) =
    match known with
        | Some(kept) -> label(u) + names(kept)
        | None -> "none"

let recursive asked (drops: List(Int)) (known: Maybe(List(Maybe(Str)))) =
    match drops with
        | slot :: rest ->
            let reaches = compute(slot :: [2, 3])
            in
                (given (u: Int) -> label(slot + u) + names(reaches)) :: asked(rest)(Some(reaches))
        | [] -> [sayer(known)]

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
    Ashes.Text.fromInt(size(keeps(steps(n)([]))(None))(0)) + "/" + Ashes.Text.fromInt(size(said(steps(n)([]))(None))(0))

let last = lastly([0])(None)

let every = keeps([0, 1, 2])(None)

let through = said([0, 1])(None)

let applied = asked([0, 1])(None)

let noise = churn(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + " " + show(last) + show(every) + show(through) + show(applied) + "| " + many(0) + "," + many(1) + "," + many(2) + "," + many(1000))
