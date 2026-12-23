// expect: used!++1,2/#1000#++1,2/c;4;+1,2+1,2/t:1/#1000#c;4;+1,2+1,2/t:1/++s:1,2/#1000#++s:1,2/c;4;+1,2+1,2/t:1/#1000#c;4;+1,2+1,2/t:1/++1,2/1,2/1,2/#1000#++1,2/1,2/1,2/++1,2/#1000#++1,2/f1,2#1000#f1,2;++#1000#++c;1;+1,2+1,2/t:1/#1000#c;1;+1,2+1,2/t:1/++s:1,2/#1000#++s:1,2/++#1000#++++#1000#++++#1000#++d++1,2/#1000#d++1,2/;++#1000#++c1;5;+1,2+1,2/t:1/#1000#c1;5;+1,2+1,2/t:1/+1+s:1,2/#1000#+1+s:1,2/++#1000#++++1,2/1,2/1,2/1,2/#1000#++1,2/1,2/1,2/1,2/++#1000#++d++1,2/#1000#d++1,2/;49328
// A function returns an arena value of a type whose one field is a list of cells with a function
// field and whose other fields hold counted values (`All([])([])([Jobs(names)])`). The counted cell
// in the list, and the list it took over, are handed to the caller with the result: from an `if`,
// beside lists and closures, through a let, out of a loop, through a function that cannot name the
// callee, and inside a further constructor. Read before and after 1,000 allocations, 300 calls.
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

let recursive inList i n prev label older last held =
    if i == n
    then [Cell(prev), Mix(label)([label, label])([older, last]), held]
    else
        inList(i + 1)(n)(churn(1 + i % 3)([]))(label + "x")(mix(older)(i))(swap(last))(Cell(prev))

let recursive inConstructor i n prev label older last held =
    if i == n
    then All([Cell(prev), held])([label, label])([older, last])
    else
        inConstructor(i + 1)(n)(churn(1 + i % 3)([]))(label + "x")(mix(older)(i))(swap(last))(Cell(prev))

let recursive inTuple i n prev label older last held =
    if i == n
    then ([Cell(prev), held], [label, label], [older, last])
    else
        inTuple(i + 1)(n)(churn(1 + i % 3)([]))(label + "x")(mix(older)(i))(swap(last))(Cell(prev))

let size u =
    []
    |> churn(1000)
    |> Ashes.Collection.List.length

let text n = "t" + Ashes.Text.fromInt(n)

let a n =
    inList(0)(n)(churn(2)([]))(text(n))([]
    |> churn(1)
    |> Jobs)([]
    |> churn(2)
    |> Jobs)(Cell([text(n)]))

let b n =
    inConstructor(0)(n)(churn(2)([]))(text(n))([]
    |> churn(1)
    |> Jobs)([]
    |> churn(2)
    |> Jobs)(Cell([text(n)]))

let c n =
    inTuple(0)(n)(churn(2)([]))(text(n))([]
    |> churn(1)
    |> Jobs)([]
    |> churn(2)
    |> Jobs)(Cell([text(n)]))

let twice show v =
    (let one = show(v)
    in
        one + "#" + Ashes.Text.fromInt(size(0)) + "#" + show(v))

type Deep =
    | Deep(All, Int)
    | Flat(List(Str))

let bb i =
    (let names = churn(2)([])
    in
        if i == 3
        then All([])([])([Jobs(names)])
        else All([])([])([]))

let bc i =
    (let names = churn(2)([])
    in
        let js = churn(i % 3)([])
        in
            All([Cell(js), Fn(given (x) -> x + i)])(names)([Jobs(names), []
            |> churn(1)
            |> Two("t")]))

let bd i =
    All([])(churn(i % 3)([]))([[]
    |> churn(2)
    |> Jobs
    |> swap])

let be i =
    (let a = bb(i)
    in
        if i % 2 == 0
        then a
        else bc(i))

let recursive bl i n acc =
    if i == n
    then All([])([])(acc)
    else
        bl(i + 1)(n)(Jobs(churn(2)([])) :: acc)

let through f i = f(i)

let dd i =
    (let names = churn(2)([])
    in
        if i % 2 == 0
        then
            Deep(All([])([])([Jobs(names)]))(i)
        else Flat(names))

let showD d =
    match d with
        | Deep(a, k) -> "d" + showAll(a)
        | Flat(xs) -> "f" + join(xs)

let run i =
    twice(showAll)(bb(i)) + twice(showAll)(bc(i)) + twice(showAll)(bd(i)) + twice(showAll)(be(i)) + twice(showAll)(bl(0)(i)([])) + twice(showAll)(through(bb)(i)) + twice(showD)(dd(i))

let recursive runs k acc =
    if k == 0
    then acc
    else
        runs(k - 1)(acc + Ashes.Text.byteLength(run(k % 7)))

Ashes.IO.print(usedThunk(Unit) + run(3) + ";" + run(0) + ";" + run(4) + ";" + Ashes.Text.fromInt(runs(300)(0)))
