// expect: used! 0 0 0 0 5 1 1 2 0 0 3 3 6 1 1 200000 183333 183333 116667 3 1 0 0 0 1 0 1 3 1 1 6 5 1 10 1 0 0 1 2893 1 0 0 0 1 0 1 3 1 1 6 5 1 10 1 0 0 1 
// A scope's cell over a list its own let holds, kept by a successor that stays in the arena: put
// onto the accumulator every turn or on some turns, by a helper written into the loop, or handed on
// as the next state. The list's slot holds one turn's value; each turn before it was lost.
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

let recursive sizes xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> sizes(rest)(acc + Ashes.Text.byteLength(x))

let weight a =
    match a with
        | Name(s) -> Ashes.Text.byteLength(s)
        | Jobs(js) -> sizes(js)(0)
        | Two(s, js) -> Ashes.Text.byteLength(s) + sizes(js)(0)
        | Fn(f) -> f(0)

let recursive total xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + weight(x))

let make k =
    (let names = churn(k % 4)([])
    in
        let z = Two("k")(names)
        in
            if k % 3 == 0
            then z
            else Jobs(names))

let forward k = make(k + 1)

let recursive gathered i acc =
    if i == 0
    then acc
    else
        gathered(i - 1)((let names = churn(i % 5)([])
        in
            let z = Jobs(names)
            in z) :: acc)

let recursive helped i acc =
    if i == 0
    then acc
    else helped(i - 1)(make(i) :: acc)

let recursive forwarded i acc =
    if i == 0
    then acc
    else forwarded(i - 1)(forward(i) :: acc)

let recursive sometimes i acc =
    if i == 0
    then acc
    else
        if i % 3 == 1
        then sometimes(i - 1)(acc)
        else
            if i % 3 == 2
            then sometimes(i - 1)(Name("n") :: acc)
            else
                sometimes(i - 1)((let names = churn(i % 4)([])
                in
                    let z = Two("t")(names)
                    in z) :: acc)

let recursive latest i n last =
    if i == n
    then last
    else
        let r =
            let names = churn(i % 6)([])
            in
                let z = Jobs(names)
                in z
        in
            if i % 3 == 2
            then latest(i + 1)(n)(last)
            else latest(i + 1)(n)(r)

let round n =
    [total(gathered(n)([]))(0), total(helped(n)([]))(0), total(forwarded(n)([]))(0), total(sometimes(n)([]))(0), Name("start")
    |> latest(0)(n)
    |> weight]

let recursive rounds ns acc =
    match ns with
        | [] -> acc
        | n :: rest -> rounds(rest)(sometimes(n % 7)([]) :: gathered(n % 5)([]) :: [latest(0)(n % 11)(Name("s"))] :: acc)

let recursive sums xss acc =
    match xss with
        | [] -> acc
        | xs :: rest ->
            sums(rest)(Ashes.Text.fromInt(total(xs)(0)) + " " + acc)

let recursive shown ns =
    match ns with
        | [] -> ""
        | n :: rest -> Ashes.Text.fromInt(n) + " " + shown(rest)

let kept = rounds([0, 1, 2, 3, 9, 100])([])

let noise = churn(1000)([])

Ashes.IO.print(usedThunk(Unit) + " " + shown(round(0)) + shown(round(1)) + shown(round(2)) + shown(round(100000)) + sums(kept)("") + Ashes.Text.fromInt(sizes(noise)(0)) + " " + sums(kept)(""))
