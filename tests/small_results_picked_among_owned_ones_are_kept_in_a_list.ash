// expect: n0 3 n0/n4/3/n0 3/4,3,2,1/3t:6,5,4,3,2,1/3 32696 4,3,2,1 3 3 3 3t:6,5,4,3,2,1 n4 3t:6,5,4,3,2,1 n4 3t:6,5,4,3,2,1 n4 4,3,2,1 4,3,2,1 4,3,2,1 7 7t:6,5,4,3,2,1 7 7t:6,5,4,3,2,1 7 7t:6,5,4,3,2,1 n8 n8 n8 4,3,2,1 11 4,3,2,1 11 4,3,2,1 11 11t:6,5,4,3,2,1 11t:6,5,4,3,2,1 11t:6,5,4,3,2,1 n12 4,3,2,1 n12 4,3,2,1 n12 | 2:4,3,2,1 2:4,3,2,1 | 0 9 26 2675019 | 4,3,2,1 3 3 3 3t:6,5,4,3,2,1 n4 3t:6,5,4,3,2,1 n4 3t:6,5,4,3,2,1 n4 4,3,2,1 4,3,2,1 4,3,2,1 7 7t:6,5,4,3,2,1 7 7t:6,5,4,3,2,1 7 7t:6,5,4,3,2,1 n8 n8 n8 4,3,2,1 11 4,3,2,1 11 4,3,2,1 11 11t:6,5,4,3,2,1 11t:6,5,4,3,2,1 11t:6,5,4,3,2,1 n12 4,3,2,1 n12 4,3,2,1 n12 | 2:4,3,2,1 2:4,3,2,1 | 0 9 26 2675019 | 1000
// A function builds two or three values and returns one of them: a list it owns, or a small value
// left in the arena (a string or a function in a constructor) that is none of the owned ones. The
// calls that built them were given integers only, so the one returned holds nothing of the others,
// which are released. A result built from a part of an owned value keeps reading it, also where an
// earlier small result was dropped. Loops of 0, 1, 2 and 100,000 iterations keep every result in a
// list, read twice after 1,000 further allocations.
type R =
    | Name(Str)
    | Jobs(List(Str))
    | Two(Str, List(Str))
    | Fn(Int -> Int)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let mk =
    given (v) ->
        let names = churn(3 + v % 4)([])
        in
            match v % 4 with
                | 0 -> Name("n" + Ashes.Text.fromInt(v))
                | 1 ->
                    names
                    |> Ashes.Collection.List.reverse
                    |> Jobs
                | 2 ->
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

let picked n =
    (let pair = (mk(n), mk(n + 1))
    in
        match pair with
            | (a, _) -> a)

let pickedLast n =
    (let a = mk(n)
    in
        let b = mk(n + 1)
        in
            if n < 0
            then a
            else b)

let pickedOfThree n =
    (let t = (mk(n), mk(n + 1), mk(n + 2))
    in
        match t with
            | (a, b, c) ->
                if n % 3 == 0
                then a
                else
                    if n % 3 == 1
                    then b
                    else c)

let partBesideReusedSpace n =
    (let b = mk(n)
    in
        let size =
            0
            |> mk
            |> show
            |> Ashes.Text.byteLength
        in
            match b with
                | Jobs(js) ->
                    Two(Ashes.Text.fromInt(size))(js)
                | other -> other)

let recursive keep i acc =
    if i <= 0
    then acc
    else keep(i - 1)(picked(i) :: pickedLast(i) :: pickedOfThree(i) :: acc)

let recursive total xs acc =
    match xs with
        | [] -> acc
        | x :: rest ->
            total(rest)(acc + Ashes.Text.byteLength(show(x)))

let bound u =
    (let a = pickedOfThree(u)
    in
        let b = picked(u + 4)
        in
            let c = pickedLast(u + 1)
            in show(a) + "/" + show(b) + "/" + show(c) + "/" + show(a))

let name = pickedOfThree(0)

let function = picked(2)

let recursive spin i acc =
    if i <= 0
    then acc
    else
        spin(i - 1)(acc + Ashes.Text.byteLength(bound(i)))

let few = keep(12)([])

let parts = [partBesideReusedSpace(1), partBesideReusedSpace(5)]

let long = keep(100000)([])

let spare =
    []
    |> churn(1000)
    |> Ashes.Collection.List.length

let showAll xs =
    xs
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join(" ")

let showSizes u =
    Ashes.Text.fromInt(total(keep(0)([]))(0)) + " " + Ashes.Text.fromInt(total(keep(1)([]))(0)) + " " + Ashes.Text.fromInt(total(keep(2)([]))(0)) + " " + Ashes.Text.fromInt(total(long)(0))

Ashes.IO.print(show(name) + " " + show(function) + " " + bound(0) + " " + bound(1) + " " + Ashes.Text.fromInt(spin(1000)(0)) + " " + showAll(few) + " | " + showAll(parts) + " | " + showSizes(Unit) + " | " + showAll(few) + " | " + showAll(parts) + " | " + showSizes(Unit) + " | " + Ashes.Text.fromInt(spare))
