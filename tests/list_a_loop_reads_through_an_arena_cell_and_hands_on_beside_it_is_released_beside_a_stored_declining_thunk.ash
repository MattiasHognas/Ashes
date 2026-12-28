// expect: used! #1000#|1,2;1,2#1000#1,2;1,2|1,2,3;1,2,3;1,2;1,2,3;1,2#1000#1,2,3;1,2,3;1,2;1,2,3;1,2|4005|;e:#1000#;e:|1;e:1#1000#1;e:1|1;1#1000#1;1|1;1#1000#1;1|1;1;1,2,3#1000#1;1;1,2,3|kept:1,2,3;kept:1,2,3#1000#kept:1,2,3;kept:1,2,3|1,2#1000#1,2
// A loop hands a counted list on and, beside it, an arena cell over the same list: consed onto its
// accumulator, or in place of a parameter. Others return a list of cells over their parameters, keep
// the old cell on some rounds, or wrap it again, and one is called through a function that cannot
// name it. Every list is kept while a cell reads it and goes to the caller with the result. Run 0, 1,
// 2, 4, 9 and 1,000 times, and read after 1,000 further allocations.
// Beside a stored declining thunk.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

type R =
    | Name(Str)
    | Jobs(List(Str))
    | Two(Str, List(Str))
    | Fn(Int -> Int)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let mk =
    given (v) ->
        let names = churn(5 + v)([])
        in
            match v % 5 with
                | 0 -> Name(Ashes.Text.fromInt(v) + "n")
                | 2 ->
                    names
                    |> Ashes.Collection.List.reverse
                    |> Jobs
                | 4 ->
                    Fn(given (x) -> x + v)
                | _ ->
                    names
                    |> Ashes.Collection.List.reverse
                    |> Two(Ashes.Text.fromInt(v) + "t")

let show a =
    match a with
        | Name(s) -> s
        | Jobs(js) -> Ashes.Text.join(",")(js)
        | Two(s, js) -> s + ":" + Ashes.Text.join(",")(js)
        | Fn(f) ->
            1
            |> f
            |> Ashes.Text.fromInt

let weight a =
    match a with
        | Name(s) -> Ashes.Text.byteLength(s)
        | Jobs(js) -> Ashes.Collection.List.length(js)
        | Two(s, js) -> Ashes.Text.byteLength(s) + Ashes.Collection.List.length(js)
        | Fn(f) -> f(0)

let showAll xs =
    xs
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join(";")

let recursive total xs acc =
    match xs with
        | [] -> acc
        | x :: rest ->
            total(rest)(acc + Ashes.Text.byteLength(show(x)))

let keep r =
    match r with
        | Jobs(js) -> Two("kept")(js)
        | other -> other

let recursive loopReplaced i n last =
    if i == n
    then last
    else
        let names = churn(2 + i % 2)([])
        in
            let w = Jobs(names)
            in loopReplaced(i + 1)(n)(w)

let afterBurn xs =
    (let noise = burn(1000)([])
    in
        showAll(xs) + "#" + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + "#" + showAll(xs))

let recursive sometimes i n last =
    if i == n
    then last
    else
        let names = churn(1 + i % 3)([])
        in
            let w = Jobs(names)
            in
                if i % 2 == 0
                then sometimes(i + 1)(n)(w)
                else sometimes(i + 1)(n)(last)

let recursive listToo i n prev last =
    if i == n
    then [Jobs(prev), last]
    else
        let names = churn(1 + i % 3)([])
        in
            let w = Jobs(names)
            in listToo(i + 1)(n)(names)(w)

let recursive rewrapped i n last =
    if i == n
    then last
    else
        let names = churn(1 + i % 3)([])
        in
            let w = Jobs(names)
            in
                rewrapped(i + 1)(n)(if i % 4 == 3
                then keep(last)
                else w)

let start = Name("a")

let apply f n = f(0)(n)(start)

let recursive both i n prev acc =
    if i == n
    then Jobs(prev) :: acc
    else
        let names = churn(2 + i % 2)([])
        in
            let w = Jobs(names)
            in both(i + 1)(n)(names)(w :: acc)

let recursive endCell i n prev =
    if i == n
    then [Jobs(prev), Two("e")(prev)]
    else
        []
        |> churn(1 + i % 3)
        |> endCell(i + 1)(n)

Ashes.IO.print(usedThunk(Unit) + " " + afterBurn(both(0)(0)([])([])) + "|" + afterBurn(both(0)(1)([])([])) + "|" + afterBurn(both(0)(4)([])([])) + "|" + Ashes.Text.fromInt(total(both(0)(1000)([])([]))(0)) + "|" + afterBurn(endCell(0)(0)([])) + "|" + afterBurn(endCell(0)(1000)([])) + "|" + afterBurn(listToo(0)(1)([])(start)) + "|" + afterBurn(listToo(0)(1000)([])(start)) + "|" + afterBurn([sometimes(0)(1)(start), sometimes(0)(2)(start), sometimes(0)(1000)(start)]) + "|" + afterBurn([rewrapped(0)(4)(start), rewrapped(0)(1000)(start)]) + "|" + afterBurn([apply(loopReplaced)(9)]))
