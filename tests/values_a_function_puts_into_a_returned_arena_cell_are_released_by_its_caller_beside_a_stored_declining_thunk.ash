// expect: used! ct1;#1000#ct1;|c1,2;#1000#c1,2;|c1,2;#1000#c1,2;|c1,2;mm.1,2.1,2/w:1,2/;c1,2;#1000#c1,2;mm.1,2.1,2/w:1,2/;c1,2;|c1,2;+1,2+1,2/#1000#c1,2;+1,2+1,2/|cf5;mf5.f5.f5/;+f5+f5:f5/#1000#cf5;mf5.f5.f5/;+f5+f5:f5/|ct3;c1,2,3,4;5;|cs6;#1000#cs6;|cs7;c1,2;#1000#cs7;c1,2;|c2,3;m1.1.2,3/;#1000#c2,3;m1.1.2,3/;|c1;c;c1,2;c1;#1000#c1;c;c1,2;c1;|c1,2;#1000#c1,2;|5893|4998|10893|5006|1000
// A function that is no loop builds values and returns them in cells the arena keeps, since a type in
// them has a function field: a text, a call's list, a let's list read by one cell and by several, in a
// list, a tuple and a constructor, chosen by an if, through two functions, and in a list built by
// recursion. The caller releases them once. The result is read twice with 1,000 allocations between,
// matched, collected, discarded, and made 1,000 times by a function a parameter holds.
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

let hs v = showHs(v)("")

let ofText n = [Cell(["t" + Ashes.Text.fromInt(n)])]

let ofCall n =
    [[]
    |> churn(n)
    |> Cell]

let ofLet n =
    (let c = churn(n)([])
    in [Cell(c)])

let shared n =
    (let c = churn(n)([])
    in [Cell(c), Mix("m")(c)([Jobs(c), Two("w")(c)]), Cell(c)])

let inParts n =
    (let c = churn(n)([])
    in ([Cell(c)], c, [Jobs(c)]))

let inFields n =
    (let s = "f" + Ashes.Text.fromInt(n)
    in All([Cell([s]), Mix(s)([s])([Jobs([s])])])([s])([Two(s)([s])]))

let branches n =
    if n % 3 == 0
    then ofText(n)
    else
        if n % 3 == 1
        then
            [[]
            |> churn(n % 5)
            |> Cell, Fn(given (x) -> x + n)]
        else []

let same (v: List(H)) = v

let through n =
    [Cell(["s" + Ashes.Text.fromInt(n)])]
    |> same
    |> same

let twoDeep n =
    match through(n) with
        | h :: _ ->
            [h, []
            |> churn(2)
            |> Cell]
        | [] -> []

let ofTail c =
    match c with
        | [] -> []
        | x :: rest -> [Cell(rest), Mix(x)([x])([Jobs(rest)])]

let recursive chain n =
    if n == 0
    then []
    else
        Cell(churn(n % 3)([])) :: chain(n - 1)

let call f n = f(n)

let recursive read f k acc =
    if k == 0
    then acc
    else
        read(f)(k - 1)(acc + Ashes.Text.byteLength(k
        |> f
        |> hs))

let recursive collect k acc =
    if k == 0
    then acc
    else
        collect(k - 1)(match []
        |> churn(k % 4)
        |> ofTail with
            | [] -> acc
            | h :: _ -> h :: acc)

let recursive ignore k acc =
    if k == 0
    then acc
    else
        match shared(3) with
            | [] -> 0
            | _ :: _ -> ignore(k - 1)(acc + 1)

let num (n: Int) = Ashes.Text.fromInt(n)

Ashes.IO.print(usedThunk(Unit) + " " + twice(hs)(ofText(1)) + "|" + twice(hs)(ofCall(2)) + "|" + twice(hs)(ofLet(2)) + "|" + twice(hs)(shared(2)) + "|" + twice(showT)(inParts(2)) + "|" + twice(showAll)(inFields(5)) + "|" + hs(branches(3)) + hs(branches(4)) + hs(branches(5)) + "|" + twice(hs)(through(6)) + "|" + twice(hs)(twoDeep(7)) + "|" + twice(hs)([]
|> churn(3)
|> ofTail) + "|" + twice(hs)(chain(4)) + "|" + twice(hs)(call(ofLet)(2)) + "|" + num(read(ofText)(1000)(0)) + "|" + num(read(branches)(1000)(0)) + "|" + num(read(twoDeep)(1000)(0)) + "|" + num([]
|> collect(1000)
|> twice(hs)
|> Ashes.Text.byteLength) + "|" + num(ignore(1000)(0)))
