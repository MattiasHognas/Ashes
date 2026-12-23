// expect: used! cp;mt.t,t.o/l/;ch;#1000#cp;mt.t,t.o/l/;ch;|c1;mtx.tx,tx.0m:o/s:l/;ch;#1000#c1;mtx.tx,tx.0m:o/s:l/;ch;|c1,2;mtxxxxx.txxxxx,txxxxx.1,2/s:l/;ch;#1000#c1,2;mtxxxxx.txxxxx,txxxxx.1,2/s:l/;ch;|cp;ch;+t,t+o/l/#1000#cp;ch;+t,t+o/l/|c1,2;ch;+txxxxx,txxxxx+1,2/s:l/#1000#c1,2;ch;+txxxxx,txxxxx+1,2/s:l/|cp;ch;+t,t+o/l/#1000#cp;ch;+t,t+o/l/|c1,2;ch;+txxxxx,txxxxx+1,2/s:l/#1000#c1,2;ch;+txxxxx,txxxxx+1,2/s:l/|ch;c1;c1;+txxxxxxx+s:l/#1000#ch;c1;c1;+txxxxxxx+s:l/|c;#1000#c;|c;c1;m1..1/;#1000#c;c1;m1..1/;|4000
// A loop ends with a value the arena keeps, since a type in it has a function field: a list, a
// constructor or a tuple of cells over its parameters, texts and lists of texts among them, and
// variants, in one exit, in two, and in the arms of a match. Every value a cell reads goes to the
// caller with the result. Run 0, 1, 5 and 1,000 rounds, read before and after 1,000 allocations.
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

let recursive inList i n prev label older last held =
    if i == n
    then [Cell(prev), Mix(label)([label, label])([older, last]), held]
    else
        inList(i + 1)(n)(churn(1 + i % 3)([]))(label + "x")(mix(older)(i))(swap(last))(held)

let recursive inConstructor i n prev label older last held =
    if i == n
    then All([Cell(prev), held])([label, label])([older, last])
    else
        inConstructor(i + 1)(n)(churn(1 + i % 3)([]))(label + "x")(mix(older)(i))(swap(last))(held)

let recursive inTuple i n prev label older last held =
    if i == n
    then ([Cell(prev), held], [label, label], [older, last])
    else
        if i == 7
        then ([held, Cell(prev), Cell(prev)], [label], [last])
        else
            inTuple(i + 1)(n)(churn(1 + i % 3)([]))(label + "x")(mix(older)(i))(swap(last))(held)

let recursive inMatch i n prev =
    if i == n
    then
        match prev with
            | [] -> [Cell(prev)]
            | x :: rest -> [Cell(rest), Cell(prev), Mix(x)(rest)([Jobs(prev)])]
    else
        []
        |> churn(1 + i % 3)
        |> inMatch(i + 1)(n)

let recursive alone i n prev =
    if i == n
    then Cell(prev)
    else
        []
        |> churn(1 + i % 3)
        |> alone(i + 1)(n)

let recursive keep k acc =
    if k == 0
    then acc
    else keep(k - 1)(alone(0)(k % 5)([]) :: acc)

let texts n =
    Cell(["h"])
    |> inList(0)(n)(["p"])("t")(Jobs(["o"]))(Jobs(["l"]))
    |> twice(given (v: List(H)) -> showHs(v)(""))

let fields n =
    Cell(["h"])
    |> inConstructor(0)(n)(["p"])("t")(Jobs(["o"]))(Jobs(["l"]))
    |> twice(showAll)

let parts n =
    Cell(["h"])
    |> inTuple(0)(n)(["p"])("t")(Jobs(["o"]))(Jobs(["l"]))
    |> twice(showT)

let arms n =
    []
    |> inMatch(0)(n)
    |> twice(given (v: List(H)) -> showHs(v)(""))

Ashes.IO.print(usedThunk(Unit) + " " + texts(0) + "|" + texts(1) + "|" + texts(5) + "|" + fields(0) + "|" + fields(5) + "|" + parts(0) + "|" + parts(5) + "|" + parts(1000) + "|" + arms(0) + "|" + arms(1000) + "|" + Ashes.Text.fromInt(""
|> showHs(keep(1000)([]))
|> Ashes.Text.byteLength))
