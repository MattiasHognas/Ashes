// expect: used!c1,2;+a+#1000#c1,2;+a+|c1,2;+a+#1000#c1,2;+a+|c1,2;ct0;+t0+#1000#c1,2;ct0;+t0+|c1,2;ct0;+t0+#1000#c1,2;ct0;+t0+~c1;+a+#1000#c1;+a+|c1;+a+#1000#c1;+a+|c1;c1,2;+t1x+#1000#c1;c1,2;+t1x+|c1;c1,2;+t1x+#1000#c1;c1,2;+t1x+~c1,2;+a+#1000#c1,2;+a+|c1,2;+a+#1000#c1,2;+a+|c1,2;c1;+t2xx+#1000#c1,2;c1;+t2xx+|c1,2;c1;+t2xx+#1000#c1,2;c1;+t2xx+~c1,2,3;+a+#1000#c1,2,3;+a+|c1,2,3;+a+#1000#c1,2,3;+a+|c1,2,3;c1,2;+t3xxx+#1000#c1,2,3;c1,2;+t3xxx+|c1,2,3;c1,2;+t3xxx+#1000#c1,2,3;c1,2;+t3xxx+~c1,2;+a+~c1,2,3;c1,2;+t0xxx+~35400
// A loop returns a tuple one part of which is an empty list whose element type nothing inside the
// function names (`([Cell(prev)], ["a"], [])`). The counted list under the cell is handed to the
// caller with the tuple: asked for where the call is an argument and where a let binds the result
// before anything names the element, after 0 to 3 turns, with one loop of three parameters and
// one of seven. 300 calls, read before and after 1,000 allocations.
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

let recursive lp i n prev =
    if i == n
    then ([Cell(prev)], ["a"], [])
    else
        []
        |> churn(1 + i % 3)
        |> lp(i + 1)(n)

let recursive wide i n prev label older last held =
    if i == n
    then ([Cell(prev), held], [label], [])
    else
        wide(i + 1)(n)(churn(1 + i % 3)([]))(label + "x")(mix(older)(i))(swap(last))(Cell(prev))

let size u =
    []
    |> churn(1000)
    |> Ashes.Collection.List.length

let text n = "t" + Ashes.Text.fromInt(n)

let twice show v =
    (let one = show(v)
    in
        one + "#" + Ashes.Text.fromInt(size(0)) + "#" + show(v))

let direct n =
    []
    |> churn(2)
    |> lp(0)(n)
    |> twice(showT)

let bound n =
    (let v =
        []
        |> churn(2)
        |> lp(0)(n)
    in twice(showT)(v))

let directWide n =
    Cell([text(n)])
    |> wide(0)(n)(churn(2)([]))(text(n))([]
    |> churn(1)
    |> Jobs)([]
    |> churn(2)
    |> Jobs)
    |> twice(showT)

let boundWide n =
    (let v =
        wide(0)(n)(churn(2)([]))(text(n))([]
        |> churn(1)
        |> Jobs)([]
        |> churn(2)
        |> Jobs)(Cell([text(n)]))
    in twice(showT)(v))

let run i = direct(i) + "|" + bound(i) + "|" + directWide(i) + "|" + boundWide(i)

let recursive runs k acc =
    if k == 0
    then acc
    else
        runs(k - 1)(acc + Ashes.Text.byteLength(run(k % 4)))

let top =
    []
    |> churn(2)
    |> lp(0)(2)

let topWide =
    wide(0)(3)(churn(2)([]))(text(0))([]
    |> churn(1)
    |> Jobs)([]
    |> churn(2)
    |> Jobs)(Cell([text(0)]))

Ashes.IO.print(usedThunk(Unit) + run(0) + "~" + run(1) + "~" + run(2) + "~" + run(3) + "~" + showT(top) + "~" + showT(topWide) + "~" + Ashes.Text.fromInt(runs(300)(0)))
