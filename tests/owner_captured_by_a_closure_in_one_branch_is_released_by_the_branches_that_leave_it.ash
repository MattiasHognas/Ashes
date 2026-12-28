// expect: 107 12 7 5 15 9 107 0 -18 -41 1199970 1630 2000
// A list and a text bound before a branch are captured there by a closure stored in a constructor,
// stored whole in another branch, and only read in the rest. Nested branches; the owner read again
// after the branch; loops of 0, 1, 2 and 100,000 rounds; values kept in a list and read after 2,000
// further allocations.
type Step =
    | Act(Int -> Int)
    | Num(Int)
    | Jobs(List(Str))

let num (n: Int) = Ashes.Text.fromInt(n)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)(num(n) :: acc)

let recursive size xs =
    match xs with
        | [] -> 0
        | _ :: rest -> 1 + size(rest)

let make (v: Int) =
    (let names = churn(5)([])
    in
        if v == 0
        then
            Act(given (x) -> x + size(names) + 100)
        else
            if v == 1
            then Num(size(names) + 5)
            else Jobs(names))

let chosen (v: Int) =
    (let names = churn(5)([])
    in
        match v with
            | 0 ->
                Act(given (x) -> x + size(names))
            | 1 -> Jobs(names)
            | 2 ->
                if size(names) == 5
                then Num(1)
                else
                    Act(given (x) -> size(names))
            | _ -> Num(size(names) + v))

let after (v: Int) =
    (let names = churn(5)([])
    in
        let step =
            if v == 0
            then
                Act(given (x) -> x + size(names))
            else Num(3)
        in (step, size(names)))

let run a k =
    match a with
        | Act(f) -> f(k)
        | Num(n) -> n + k
        | Jobs(js) -> size(js) + k

let runAfter v k =
    match after(v) with
        | (step, n) -> run(step)(k) + n

let recursive loop i acc =
    if i == 0
    then acc
    else
        loop(i - 1)(acc + run(make(i - i / 3 * 3))(2) - 30)

let recursive keep i acc =
    if i == 0
    then acc
    else keep(i - 1)(chosen(i - i / 4 * 4) :: acc)

let recursive total steps acc =
    match steps with
        | [] -> acc
        | s :: rest -> total(rest)(acc + run(s)(20))

let act = make(0)

let kept = keep(66)([])

let noise =
    []
    |> churn(2000)
    |> size

Ashes.IO.print(num(run(act)(2)) + " " + num(run(make(1))(2)) + " " + num(run(make(2))(2)) + " " + num(run(chosen(1))(0)) + " " + num(runAfter(0)(5)) + " " + num(runAfter(1)(1)) + " " + num(run(act)(2)) + " " + num(loop(0)(0)) + " " + num(loop(1)(0)) + " " + num(loop(2)(0)) + " " + num(loop(100000)(0)) + " " + num(total(kept)(0)) + " " + num(noise))
