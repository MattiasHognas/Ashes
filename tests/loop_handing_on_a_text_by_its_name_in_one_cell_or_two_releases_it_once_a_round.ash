// expect: 4,4/1000|8,1000/1000|4,12
type Box =
    | Cell(Str)
    | Fn(Int -> Int)

type Rec =
    | item: Str
    | n: Int

let num (n: Int) = Ashes.Text.fromInt(n)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(num(n) :: acc)

let recursive count xs (acc: Int) =
    match xs with
        | [] -> acc
        | _ :: rest -> count(rest)(acc + 1)

let size (t: Str) = Ashes.Text.length(t)

let held h =
    match h with
        | Cell(t) -> size(t)
        | Fn(f) -> f(1)

let recursive first i n view prev =
    if i == n
    then (held(view), size(prev))
    else
        let more = num(i) + "x"
        in first(i + 1)(n)(Cell(more))(more)

let recursive all i n prev view acc =
    if i == n
    then (held(view) + size(prev), count(acc)(0))
    else
        let more = num(i) + "x"
        in all(i + 1)(n)(more)(Cell(more))(Cell(more) :: acc)

let recursive moved i n view k =
    if i == n
    then held(view) + k
    else
        let more = num(i) + "x"
        in moved(i + 1)(n)(Cell(more))(0)

let recursive pair i n view other prev =
    if i == n
    then held(view) + held(other) + size(prev)
    else
        let more = num(i) + "x"
        in pair(i + 1)(n)(Cell(more))(Cell(more))(more)

let show p =
    match p with
        | (a, b) ->
            let junk = churn(1000)([])
            in
                num(a) + "," + num(b) + "/" + num(count(junk)(0))

let one (n: Int) =
    ""
    |> first(0)(n)(Cell(""))
    |> show

let two (n: Int) =
    []
    |> all(0)(n)("")(Cell(""))
    |> show

let three (n: Int) =
    num(moved(0)(n)(Cell(""))(0)) + "," + num(pair(0)(n)(Cell(""))(Cell(""))(""))

Ashes.IO.print(one(1000) + "|" + two(1000) + "|" + three(1000))
