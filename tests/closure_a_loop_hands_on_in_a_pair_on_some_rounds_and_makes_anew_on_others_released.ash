// expect: k19:/k18:k19 | k20:k21/k18:k19 | k19/k17k1 | k20/k20k1 | k18/k15k1 | k21/k18k1 | 1000
// A loop's state is a pair with a closure: one arm hands the closure of the state on, another makes one over the state, in a pair with a new text, a new pair, or a part of the state.
let tx (i: Int) = "k" + Ashes.Text.fromInt(i)

let show (st: (Str, List(Str))) =
    match st with
        | (s, js) -> s + ":" + Ashes.Text.join(",")(js)

let last (st: ((Str, List(Str)), Int -> Str)) =
    match st with
        | (p, f) -> show(p) + "/" + f(1)

let recursive chosen (i: Int) (n: Int) (st: ((Str, List(Str)), Int -> Str)) =
    if i == n
    then last(st)
    else
        match st with
            | (q, f) ->
                chosen(i + 1)(n)(if i % 2 == 0
                then ((tx(i), [tx(i + 1)]), f)
                else
                    ((tx(i), []), given (j: Int) -> show(q)))

let recursive text (i: Int) (n: Int) (st: (Str, Int -> Str)) =
    if i == n
    then
        match st with
            | (s, f) -> s + "/" + f(1)
    else
        match st with
            | (s, f) ->
                text(i + 1)(n)(if i % 3 == 0
                then
                    (s, given (j: Int) -> s + tx(j))
                else (tx(i), f))

let recursive named (i: Int) (n: Int) (st: (Str, Int -> Str)) =
    if i == n
    then
        match st with
            | (s, f) -> s + "/" + f(1)
    else
        match st with
            | (s, f) ->
                let next =
                    if i % 3 == 0
                    then
                        (tx(i), given (j: Int) -> s + tx(j))
                    else (s, f)
                in named(i + 1)(n)(next)

let start (i: Int) =
    ((tx(i), [tx(i + 1), tx(i + 2)]), given (j: Int) -> "z")

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(tx(n) :: acc)

let shown =
    [5
    |> start
    |> chosen(0)(20), 5
    |> start
    |> chosen(0)(21), text(0)(20)((tx(5), tx)), text(0)(22)((tx(5), tx)), named(0)(20)((tx(5), tx)), named(0)(22)((tx(5), tx))]

let noise =
    []
    |> burn(1000)
    |> Ashes.Collection.List.length

Ashes.IO.print(Ashes.Text.join(" | ")(shown) + " | " + Ashes.Text.fromInt(noise))
