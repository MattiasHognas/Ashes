// expect: used! ||6t,11,10,9,8,7,6,5,4,3,2,1#1000#6t,11,10,9,8,7,6,5,4,3,2,1|6t*:lit,6t,11,10,9,8,7,6,5,4,3,2,1;11;3t*:lit,3t,8,7,6,5,4,3,2,1;8;6:5,4,3,2,1;1t*:lit,1t,6,5,4,3,2,1;1t#1000#6t*:lit,6t,11,10,9,8,7,6,5,4,3,2,1;11;3t*:lit,3t,8,7,6,5,4,3,2,1;8;6:5,4,3,2,1;1t*:lit,1t,6,5,4,3,2,1;1t|1:1,2,3,4;mark;1:1,2,3,4#1000#1:1,2,3,4;mark;1:1,2,3,4|371410|530963|738890|950
// A let builds a value from the parts of a handed-over result, or a cell over a fresh list, and only
// one branch's self call keeps it. That branch copies what the value was built from into the arena,
// builds the let's own cells again over the copy and releases the counted one; the branch that does
// not keep it copies nothing and its back edge releases it. One let is built from another, one value
// is kept once in a thousand iterations, and results are read again after further allocations.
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

let app f = f(0)

let captureInResult n =
    Fn(given (x) ->
        x + weight(mk(n)))

let viaCapture n =
    (let r = mk(n)
    in
        let f =
            given (v) -> r
        in app(f))

let showAll xs =
    xs
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join(";")

let recursive total xs acc =
    match xs with
        | [] -> acc
        | x :: rest ->
            total(rest)(acc + Ashes.Text.byteLength(show(x)))

let wanted a = weight(a) % 2 == 0

let recursive loopKeep i n acc =
    if i == n
    then acc
    else
        let x = viaCapture(i % 7)
        in
            match x with
                | Two(s, js) ->
                    let z = Jobs(s :: js)
                    in
                        if wanted(z)
                        then loopKeep(i + 1)(n)(z :: acc)
                        else loopKeep(i + 1)(n)(acc)
                | _ -> loopKeep(i + 1)(n)(acc)

let recursive loopBuilt i n acc =
    if i == n
    then acc
    else
        let x = viaCapture(i % 7)
        in
            match x with
                | Two(s, js) ->
                    let tag = s + "*"
                    in
                        let z = Two(tag)("lit" :: s :: js)
                        in
                            let pair = [z, x, z]
                            in
                                match z with
                                    | Two(_, _ :: _ :: h :: rest) ->
                                        if i % 3 == 0
                                        then
                                            acc
                                            |> Ashes.Collection.List.append([z, Name(h)])
                                            |> loopBuilt(i + 1)(n)
                                        else
                                            if i % 3 == 1
                                            then loopBuilt(i + 1)(n)(Two(h)(rest) :: z :: Name(s) :: acc)
                                            else loopBuilt(i + weight(z) - weight(z) + 1)(n)(acc)
                                    | _ -> pair
                | _ -> loopBuilt(i + 1)(n)(acc)

let recursive loopFresh i n acc =
    if i == n
    then acc
    else
        let w =
            []
            |> churn(3 + i % 2)
            |> Two(Ashes.Text.fromInt(i))
        in
            match w with
                | Two(_, _ :: _ :: _ :: _ :: _) -> loopFresh(i + 1)(n)(w :: Name("mark") :: w :: acc)
                | Two(t, _) -> loopFresh(i + 1)(n)(acc)
                | _ -> acc

let recursive loopRare i n acc =
    if i == n
    then acc
    else
        let w =
            []
            |> churn(3)
            |> Jobs
        in
            let x = viaCapture(1)
            in
                match x with
                    | Two(s, js) ->
                        let z = Jobs(s :: js)
                        in
                            if i % 1000 == 0
                            then loopRare(i + 1)(n)(w :: z :: acc)
                            else loopRare(i + 1 + weight(z) - 7 + weight(w) - 3)(n)(acc)
                    | _ -> loopRare(i + 1)(n)(acc)

let afterBurn xs =
    (let noise = burn(1000)([])
    in
        showAll(xs) + "#" + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + "#" + showAll(xs))

Ashes.IO.print(usedThunk(Unit) + " " + showAll(loopKeep(0)(0)([])) + "|" + showAll(loopKeep(0)(2)([])) + "|" + afterBurn(loopKeep(0)(9)([])) + "|" + afterBurn(loopBuilt(0)(9)([])) + "|" + afterBurn(loopFresh(0)(3)([])) + "|" + Ashes.Text.fromInt(total(loopKeep(0)(100000)([]))(0)) + "|" + Ashes.Text.fromInt(total(loopBuilt(0)(50000)([]))(0)) + "|" + Ashes.Text.fromInt(total(loopFresh(0)(50000)([]))(0)) + "|" + Ashes.Text.fromInt(total(loopRare(0)(50000)([]))(0)))
