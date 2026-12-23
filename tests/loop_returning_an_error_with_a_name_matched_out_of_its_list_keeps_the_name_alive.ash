// expect: 78119 E:mod6?name5 E:name1name2name3name4w4 Oname3name2name1|78119 E:mod6?name5 E:name1name2name3name4w4 Oname3name2name11000
// A loop returns an error constructor holding a name it matched out of its list, or a whole list
// matched out of a list of lists. The arm gives its own reference to the name up before the return
// copies the error, so the loop still has to hold the list then. Up to 6 rounds, 6,000 results kept
// in a list, read twice after 1,000 further allocations.
type Err =
    | Unknown(Str, Str)
    | Deep(List(Str), Str)
    | Dup(Str)

type Res =
    | Bad(Err)
    | Fine(List(Str))

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)("name" + Ashes.Text.fromInt(i) :: acc)

let recursive has x xs =
    match xs with
        | [] -> false
        | y :: rest ->
            if x == y
            then true
            else has(x)(rest)

let step m n acc =
    if has(n)(acc)
    then Error(Dup(m + n))
    else Ok(n :: acc)

let recursive add m names known reversed =
    match names with
        | [] -> Ok(reversed)
        | name :: rest ->
            if has(name)(known)
            then
                match step(m)(name)(reversed) with
                    | Error(e) -> Error(e)
                    | Ok(next) -> add(m)(rest)(known)(next)
            else
                name
                |> Unknown(m)
                |> Error

let recursive find xss want =
    match xss with
        | [] -> Error(Dup("none"))
        | xs :: rest ->
            if Ashes.Collection.List.length(xs) == want
            then
                "w" + Ashes.Text.fromInt(want)
                |> Deep(xs)
                |> Error
            else find(rest)(want)

let recursive join acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> join(acc + x)(rest)

let showE e =
    match e with
        | Unknown(a, b) -> a + "?" + b
        | Deep(xs, b) -> join("")(xs) + b
        | Dup(a) -> a

let show r =
    match r with
        | Error(e) -> "E:" + showE(e)
        | Ok(xs) -> "O" + join("")(xs)

let one i =
    add("mod" + Ashes.Text.fromInt(i))(build(i % 7)([]))(build(4)([]))([])

let two i = find(build(3)([]) :: build(i % 5)([]) :: [])(i % 5)

let recursive keep i acc =
    if i == 0
    then acc
    else keep(i - 1)(one(i) :: two(i) :: acc)

let recursive all xs acc =
    match xs with
        | [] -> acc
        | x :: rest ->
            all(rest)(acc + Ashes.Text.length(show(x)))

let kept = keep(3000)([])

let noise =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

let line u =
    Ashes.Text.fromInt(all(kept)(0)) + " " + show(one(6)) + " " + show(two(4)) + " " + show(one(3))

Ashes.IO.print(line(Unit) + "|" + line(Unit) + Ashes.Text.fromInt(noise))
