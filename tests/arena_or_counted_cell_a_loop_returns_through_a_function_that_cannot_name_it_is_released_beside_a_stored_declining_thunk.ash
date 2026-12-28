// expect: used! c1,2#1000#c1,2|csc1,2,3#1000#c1,2,3|csc1,2#1000#c1,2|cs#1000#cs|c1,2me.f.#1000#me.f.|c1,2#1000#c1,2|3334|3668|4001
// A loop returns a cell of a type with a function field, called through a function that takes any
// function and so cannot name it: the cell it builds at its end, the one its last round made, from a
// call and through lets, the one it was given, and one of an early exit. The cell, and the list it
// reads, are released once by the caller that knows the type. Run 0 to 9 rounds, read before and
// after 1,000 allocations, and called 1,000 times.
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
    | Jobs(List(Str))
    | Two(Str, List(Str))

type H =
    | Cell(List(Str))
    | Mix(Str, List(Str), List(R))
    | Fn(Int -> Int)

type All =
    | All(List(H), List(Str), List(R))

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let swap r =
    match r with
        | Jobs(js) -> Two("s")(js)
        | Two(s, js) -> Jobs(js)

let mix r n =
    match r with
        | Jobs(js) -> Two(Ashes.Text.fromInt(n) + "m")(js)
        | Two(s, js) ->
            if n % 3 == 0
            then Two(s + "+")(js)
            else
                []
                |> churn(2)
                |> Jobs

let join = Ashes.Text.join(",")

let showR r =
    match r with
        | Jobs(js) -> join(js)
        | Two(s, js) -> s + ":" + join(js)

let recursive showRs rs s =
    match rs with
        | [] -> s
        | r :: rest -> showRs(rest)(s + showR(r) + "/")

let showH h =
    match h with
        | Cell(js) -> "c" + join(js)
        | Mix(s, js, rs) -> "m" + s + "." + join(js) + "." + showRs(rs)("")
        | Fn(f) ->
            1
            |> f
            |> Ashes.Text.fromInt

let recursive showHs hs s =
    match hs with
        | [] -> s
        | h :: rest -> showHs(rest)(s + showH(h) + ";")

let showAll a =
    match a with
        | All(hs, ts, rs) -> showHs(hs)("") + "+" + join(ts) + "+" + showRs(rs)("")

let showT t =
    match t with
        | (hs, ts, rs) -> showHs(hs)("") + "+" + join(ts) + "+" + showRs(rs)("")

let size u =
    []
    |> churn(1000)
    |> Ashes.Collection.List.length

let twice show v =
    (let one = show(v)
    in
        one + "#" + Ashes.Text.fromInt(size(0)) + "#" + show(v))

let recursive made i n =
    if i == n
    then
        []
        |> churn(2)
        |> Cell
    else made(i + 1)(n)

let recursive last i n held =
    if i == n
    then held
    else
        []
        |> churn(1 + i % 3)
        |> Cell
        |> last(i + 1)(n)

let recursive lets i n held =
    if i == n
    then held
    else
        let names = churn(2)([])
        in
            let w = Cell(names)
            in lets(i + 1)(n)(w)

let recursive same i n held =
    if i == n
    then held
    else same(i + 1)(n)(held)

let recursive early i n held =
    if i == n
    then held
    else
        if i == 3
        then Mix("e")(["f"])([])
        else
            []
            |> churn(2)
            |> Cell
            |> early(i + 1)(n)

let two f n = f(0)(n)

let three f n = f(0)(n)(Cell(["s"]))

let deeper f n = three(f)(n)

let recursive read f k acc =
    if k == 0
    then acc
    else
        read(f)(k - 1)(acc + Ashes.Text.byteLength(k % 6
        |> three(f)
        |> showH))

let num (n: Int) = Ashes.Text.fromInt(n)

Ashes.IO.print(usedThunk(Unit) + " " + twice(showH)(two(made)(3)) + "|" + showH(three(last)(0)) + twice(showH)(three(last)(9)) + "|" + showH(three(lets)(0)) + twice(showH)(three(lets)(4)) + "|" + twice(showH)(three(same)(4)) + "|" + showH(three(early)(2)) + twice(showH)(three(early)(9)) + "|" + twice(showH)(deeper(last)(5)) + "|" + num(read(last)(1000)(0)) + "|" + num(read(lets)(1000)(0)) + "|" + num(read(early)(1000)(0)))
