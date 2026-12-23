// expect: used! a;1,2;1,2#1000#a;1,2;1,2|1,2;1,2#1000#1,2;1,2|4t;19#1000#4t;19|1;1,2#1000#1;1,2|1;5;5#1000#1;5;5|1,2,3;1,2,3;20000#1000#1,2,3;1,2,3;20000
// A let binds a cell over a fresh list, over a let's list or over a let's text, of a type whose
// function field is admitted to counted data, and the self call hands the cell on by name: in place
// of a counted parameter, shifted to a second one, and on one of three branches. The parameter takes
// a counted copy of the arena cell, whose field an owned slot or the let still holds: the copy
// released it as if the cell owned it, a second time (a crash).
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

type R =
    | Name(Str)
    | Jobs(List(Str))
    | Fn(Int -> Int)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let weight a =
    match a with
        | Name(s) -> Ashes.Text.byteLength(s)
        | Jobs(js) -> Ashes.Collection.List.length(js)
        | Fn(f) -> f(0)

let show a =
    match a with
        | Name(s) -> s
        | Jobs(js) -> Ashes.Text.join(",")(js)
        | Fn(f) ->
            1
            |> f
            |> Ashes.Text.fromInt

let showAll xs =
    xs
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join(";")

let recursive loopFresh i n last =
    if i == n
    then last
    else
        let w =
            []
            |> churn(2 + i % 2)
            |> Jobs
        in loopFresh(i + 1)(n)(w)

let recursive loopNames i n last =
    if i == n
    then last
    else
        let names = churn(2 + i % 2)([])
        in
            let w = Jobs(names)
            in loopNames(i + 1 + Ashes.Collection.List.length(names) - Ashes.Collection.List.length(names))(n)(w)

let recursive loopText i n last sum =
    if i == n
    then
        [last, sum
        |> Ashes.Text.fromInt
        |> Name]
    else
        let label = Ashes.Text.fromInt(i) + "t"
        in
            let w = Name(label)
            in loopText(i + 1)(n)(w)(sum + weight(last) + weight(w))

let recursive loopShift i n older last =
    if i == n
    then [older, last]
    else
        let w =
            []
            |> churn(1 + i % 3)
            |> Jobs
        in loopShift(i + 1)(n)(last)(w)

let recursive loopBranches i n last =
    if i == n
    then last
    else
        let w =
            []
            |> churn(1 + i % 3)
            |> Jobs
        in
            if i % 3 == 0
            then loopBranches(i + 1)(n)(w)
            else
                if i % 3 == 1
                then
                    loopBranches(i + 1)(n)(Fn(given (x) -> x + i))
                else loopBranches(i + 1)(n)(last)

let afterBurn xs =
    (let noise = churn(1000)([])
    in
        showAll(xs) + "#" + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + "#" + showAll(xs))

Ashes.IO.print(usedThunk(Unit) + " " + afterBurn([loopFresh(0)(0)(Name("a")), loopFresh(0)(1)(Name("a")), loopFresh(0)(5)(Name("a"))]) + "|" + afterBurn([loopNames(0)(1)(Name("a")), loopNames(0)(5)(Name("a"))]) + "|" + afterBurn(loopText(0)(5)(Name("a"))(0)) + "|" + afterBurn(loopShift(0)(5)(Name("a"))(Name("b"))) + "|" + afterBurn([loopBranches(0)(4)(Name("a")), loopBranches(0)(5)(Name("a")), loopBranches(0)(6)(Name("a"))]) + "|" + afterBurn([loopFresh(0)(20000)(Name("a")), loopNames(0)(20000)(Name("a")), loopBranches(0)(20000)(Name("a"))]))
