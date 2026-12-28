// expect: 12.key9=value,key,9,value, key52=value364key2=value,key,2,value,+key+key2=value,key,2,value,+key1=v,key,1,v,+key92=value644 key51=value357key1=value,key,1,value,+key+key1=value,key,1,value,+key1=v,key,1,v,+key91=value637
// The groups capturesFrom returns are views of its second argument, the subject: the subject lives as long as they are read, a subject built in place is released once, and the arguments are evaluated in order.
import Ashes.IO
import Ashes.Text
let build n = "key" + Ashes.Text.fromInt(n) + "=value" + Ashes.Text.fromInt(n * 7)

let recursive joinGroups (gs: List(Maybe(Str))) (acc: Str) =
    match gs with
        | [] -> acc
        | None :: rest -> joinGroups(rest)(acc + "-")
        | Some(g) :: rest -> joinGroups(rest)(acc + g + ",")

let shown (gs: Maybe(List(Maybe(Str)))) =
    match gs with
        | None -> "none"
        | Some(xs) -> joinGroups(xs)("")

let code = Ashes.Internal.Regex.compileRaw("([a-z]+)([0-9]+)=([a-z]+)")

let source (n: Int) =
    Ashes.Internal.Regex.compileRaw("([a-z]+)([0-9]+)=" + (if n > 5
    then "([a-z]+)"
    else "(v)"))

let named (n: Int) =
    (let subject = build(n)
    in
        match Ashes.Internal.Regex.capturesFrom(code)(subject)(0) with
            | None -> "none"
            | Some(gs) ->
                let other = build(n + 50)
                in joinGroups(gs)(other))

let second (n: Int) =
    (let subject = build(n)
    in
        match Ashes.Internal.Regex.capturesFrom(code)(subject)(0) with
            | Some(_ :: Some(g) :: _) -> g
            | _ -> "none")

let inPlace (n: Int) =
    0
    |> Ashes.Internal.Regex.capturesFrom(source(n))(build(1))
    |> shown

let groups (n: Int) =
    (let subject = build(n)
    in Ashes.Internal.Regex.capturesFrom(code)(subject)(0))

let recursive loop (n: Int) (acc: Str) =
    if n <= 0
    then acc
    else
        let kept = groups(n)
        in
            let noise = build(n + 90)
            in loop(n - 1)(acc + " " + named(n) + "+" + second(n) + "+" + shown(kept) + "+" + inPlace(n) + "+" + noise)

let notedSource (n: Int) =
    (let _ = Ashes.IO.write("1")
    in source(n))

let notedSubject (n: Int) =
    (let _ = Ashes.IO.write("2")
    in build(n))

let ordered (n: Int) =
    match Ashes.Internal.Regex.capturesFrom(notedSource(n))(notedSubject(n))(0) with
        | None -> "none"
        | Some(gs) -> joinGroups(gs)(".")

Ashes.IO.print(ordered(9) + loop(2)(""))
