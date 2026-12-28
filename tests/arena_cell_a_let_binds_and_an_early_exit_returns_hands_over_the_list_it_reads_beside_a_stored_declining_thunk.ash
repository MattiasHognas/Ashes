// expect: used! csc1,2c1,2#1000#c1,2|c1,2;#1000#c1,2;c1;c1,2,3;#1000#c1;c1,2,3;|c1,2;c1,2;#1000#c1,2;c1,2;c1,2;c1,2;c1,2;c1,2;#1000#c1,2;c1,2;c1,2;c1,2;|c1,2;+1,2+#1000#c1,2;+1,2+|c1,2;c1,2;#1000#c1,2;c1,2;co;|c1,2;c1,2;+1,2+1,2/#1000#c1,2;c1,2;+1,2+1,2/|c1,2;c1,2;#1000#c1,2;c1,2;c1,2,3;|8668
// A let binds a list, a second let a cell over it that the arena keeps, since its type has a function
// field, and the cell is returned before the loop has run its rounds: on its own, in a list with the
// last round's, consed onto the accumulator, and in a constructor beside the list itself. A function
// that is no loop returns such a cell twice, beside its list, and through a let. The list goes to the
// caller with the result. Read before and after 1,000 allocations, and run 1,000 times.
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

let recursive alone i n last =
    if i == n
    then last
    else
        let names = churn(2)([])
        in
            let w = Cell(names)
            in
                if i == 3
                then w
                else alone(i + 1)(n)(w)

let recursive listed i n last =
    if i == n
    then [last]
    else
        let names = churn(1 + i % 3)([])
        in
            let w = Cell(names)
            in
                if i == 3
                then [w, last]
                else listed(i + 1)(n)(w)

let recursive consed i n acc =
    if i == n
    then acc
    else
        let names = churn(2)([])
        in
            let w = Cell(names)
            in
                if i == 3
                then w :: acc
                else consed(i + 1)(n)(w :: acc)

let recursive beside i n last =
    if i == n
    then All([last])([])([])
    else
        let names = churn(2)([])
        in
            let w = Cell(names)
            in
                if i == 3
                then All([w])(names)([])
                else beside(i + 1)(n)(w)

let recursive kept i n last =
    if i == n
    then last
    else
        let names = churn(2)([])
        in
            let w = Cell(names)
            in
                if i == 3
                then w
                else
                    if i == 1
                    then kept(i + 1)(n)(last)
                    else kept(i + 1)(n)(w)

let pickTwice n =
    (let names = churn(n)([])
    in
        let w = Cell(names)
        in
            if n % 2 == 0
            then [w, w]
            else [Cell(["o"])])

let pickAll n =
    (let names = churn(n)([])
    in
        let w = Cell(names)
        in ([w, Cell(names)], names, [Jobs(names)]))

let pickList n =
    (let names = churn(n)([])
    in
        let w = Cell(names)
        in
            let hs = [w, w]
            in
                if n == 2
                then hs
                else [w])

let recursive read k acc =
    if k == 0
    then acc
    else
        read(k - 1)(acc + Ashes.Text.byteLength(Cell(["s"])
        |> kept(0)(k % 6)
        |> showH) + Ashes.Text.byteLength(showHs(pickTwice(k % 4))("")))

let hs v = showHs(v)("")

let s = Cell(["s"])

Ashes.IO.print(usedThunk(Unit) + " " + showH(alone(0)(0)(s)) + showH(alone(0)(2)(s)) + twice(showH)(alone(0)(20)(s)) + "|" + twice(hs)(listed(0)(2)(s)) + twice(hs)(listed(0)(20)(s)) + "|" + twice(hs)(consed(0)(2)([])) + twice(hs)(consed(0)(20)([])) + "|" + twice(showAll)(beside(0)(20)(s)) + "|" + twice(hs)(pickTwice(2)) + hs(pickTwice(3)) + "|" + twice(showT)(pickAll(2)) + "|" + twice(hs)(pickList(2)) + hs(pickList(3)) + "|" + Ashes.Text.fromInt(read(1000)(0)))
