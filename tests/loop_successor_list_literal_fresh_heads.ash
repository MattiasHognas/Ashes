// expect: t2:c1,c2,t2;z;t4|z;z|t2:c1,c2,t2;z;t4|t6:t6;t8|t2:c1,c2,t2;t4|/t24;t26:c1,c2,t26//t28;t30:t30/#4932
type Entry =
    | Name(Str)
    | Two(Str, List(Str))
    | Zero

let text i = "t" + Ashes.Text.fromInt(i)

let recursive grown k n acc =
    match n with
        | 0 -> acc
        | _ -> grown(k)(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let entry i =
    match i % 4 with
        | 0 ->
            i
            |> text
            |> Name
        | 2 ->
            [text(i)]
            |> grown(i)(i % 3)
            |> Two(text(i))
        | _ -> Zero

let entries i =
    if i % 5 == 4
    then []
    else [entry(i), entry(i + 1), entry(i + 2)]

let rest (x: List(Entry)) =
    match x with
        | h :: _ :: t -> h :: t
        | o -> o

let showEntry r =
    match r with
        | Name(s) -> s
        | Two(s, js) -> s + ":" + Ashes.Text.join(",")(js)
        | Zero -> "z"

let show v =
    v
    |> Ashes.Collection.List.map(showEntry)
    |> Ashes.Text.join(";")

let recursive inlined i n st =
    if i == n
    then st
    else
        i
        |> entries
        |> inlined(i + 1)(n)

let recursive arms i n st =
    if i == n
    then st
    else
        arms(i + 1)(n)(if i % 3 == 2
        then st
        else [entry(i), entry(i + 2)])

let recursive matched i n st =
    if i == n
    then st
    else
        matched(i + 1)(n)(match (entries(i), i) with
            | (x, _) -> x)

let recursive rebuilt i n st =
    if i == n
    then st
    else
        rebuilt(i + 1)(n)(match [entries(i), entries(i + 4)] with
            | _ :: x :: _ -> rest(x)
            | _ -> st)

let recursive ping i n st =
    if i == n
    then st
    else
        i
        |> entries
        |> rest
        |> pong(i + 1)(n)
and pong i n st =
    if i == n
    then st
    else
        ping(i + 1)(n)(match [entries(i)] with
            | x :: _ -> x
            | [] -> st)

let all n =
    show(inlined(0)(n)([])) + "/" + show(arms(0)(n)([])) + "/" + show(matched(0)(n)([])) + "/" + show(rebuilt(0)(n)([])) + "/" + show(ping(0)(n)([]))

let kept = [inlined(0)(3)([]), arms(0)(3)([]), matched(0)(3)([]), rebuilt(0)(3)([]), ping(0)(3)([])]

let noise =
    []
    |> grown(1)(1000)
    |> Ashes.Collection.List.length

let recursive rounds i acc =
    if i == 100
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(all(i % 7)))

Ashes.IO.print(Ashes.Text.join("|")(Ashes.Collection.List.map(show)(kept)) + "|" + all(25) + "#" + Ashes.Text.fromInt(noise + rounds(0)(0)))
