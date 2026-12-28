// expect: used! 1 1 2 2 46 2 339 7006 2000 / 1 1 2 2 46 2 339 7006 2000 / 42
// A loop's next value is a cell over a list a let or a match binds, around the last value, beside a
// part of it, and on one arm of several. A constructor storing the binding is no call that hands it
// back: the cell is not copied before the let releases the list. The answers are read twice, with
// other work between, and four of them once more at the end.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

type R =
    | Name(Str)
    | Jobs(List(Str))
    | Two(Str, List(Str))
    | Both(List(Str), List(Str))
    | In(R, List(Str))

type Rec =
    | label: Str
    | parts: List(Str)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let len xs = Ashes.Collection.List.length(xs)

let size xs =
    xs
    |> Ashes.Text.join("")
    |> Ashes.Text.byteLength

let recursive weight a =
    match a with
        | Name(s) -> Ashes.Text.byteLength(s)
        | Jobs(js) -> size(js)
        | Two(s, js) -> Ashes.Text.byteLength(s) + size(js)
        | Both(xs, ys) -> size(xs) + size(ys)
        | In(r, js) -> weight(r) + size(js)

let recursive total xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + weight(x))

let recursive recTotal (xs: List(Rec)) acc =
    match xs with
        | [] -> acc
        | x :: rest -> recTotal(rest)(acc + size(x.parts) + Ashes.Text.byteLength(x.label))

let make k =
    (let names = churn(k)([])
    in
        if k > 3
        then Two("k")(names)
        else Jobs(names))

let viaMatch k =
    match churn(k)([]) with
        | first :: rest -> Two(first)(rest)
        | [] -> Name("none")

let viaPair k =
    (let pair = (churn(k)([]), Ashes.Text.fromInt(k))
    in
        match pair with
            | (names, text) -> Two(text)(names))

let boxed k =
    (let inner = make(k)
    in In(inner)(["b"]))

let taken r k =
    (let names = churn(k)([])
    in
        match r with
            | Two(s, js) -> Both(js)(names)
            | Both(xs, _) -> Two("both")(xs)
            | other -> In(other)(names))

let recursive held i last =
    if i == 0
    then last
    else
        i
        |> make
        |> held(i - 1)

let recursive heldMatch i last =
    if i == 0
    then last
    else
        i
        |> viaMatch
        |> heldMatch(i - 1)

let recursive heldPair i last =
    if i == 0
    then last
    else
        i
        |> viaPair
        |> heldPair(i - 1)

let recursive heldBox i last =
    if i == 0
    then last
    else
        i
        |> boxed
        |> heldBox(i - 1)

let recursive heldTaken i last =
    if i == 0
    then last
    else
        i
        |> taken(last)
        |> heldTaken(i - 1)

let recursive heldNamed i last =
    if i == 0
    then last
    else
        let names = churn(i)([])
        in
            let z = Two("z")(names)
            in
                if i % 2 == 0
                then heldNamed(i - 1)(z)
                else
                    names
                    |> Both(names)
                    |> heldNamed(i - 1)

let recursive heldArm i last sum =
    match i % 3 with
        | 0 ->
            if i == 0
            then sum + weight(last)
            else
                heldArm(i - 1)(make(i))(sum + weight(last))
        | 1 ->
            heldArm(i - 1)(let names = churn(i % 5)([])
            in In(last)(names))(sum + 1)
        | _ ->
            heldArm(i - 1)(boxed(i % 6))(sum + weight(last))

let recursive swapped i left right =
    if i == 0
    then weight(left) * 1000 + weight(right)
    else
        i % 4
        |> taken(left)
        |> swapped(i - 1)(right)

let noise n =
    []
    |> churn(n)
    |> len

let show v = Ashes.Text.fromInt(v)

let line u =
    [Name("n")
    |> held(6)
    |> weight, Name("n")
    |> heldMatch(6)
    |> weight, Name("n")
    |> heldPair(6)
    |> weight, Name("n")
    |> heldBox(6)
    |> weight, Name("n")
    |> heldTaken(9)
    |> weight, Name("n")
    |> heldNamed(7)
    |> weight, heldArm(30)(Name("n"))(0), []
    |> churn(2)
    |> Two("r")
    |> swapped(12)(Name("l")), noise(2000)]
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join(" ")

let kept = [held(5)(Name("n")), heldBox(5)(Name("n")), heldTaken(8)(Name("n")), heldNamed(4)(Name("n"))]

Ashes.IO.print(usedThunk(Unit) + " " + line(0) + " / " + line(1) + " / " + show(total(kept)(0)))
