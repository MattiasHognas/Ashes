// expect: s1;s2;|s1.s2.r;3| 17000
type Rec =
    | name: Str
    | jobs: List(Str)

let str (n: Int) = "s" + Ashes.Text.fromInt(n)

let ofList found =
    match found with
        | Some(x :: _) -> x + ";"
        | Some([]) -> ";"
        | None -> "-"

let ofText found =
    match found with
        | Some(s) -> s
        | None -> "-"

let ofRec found =
    match found with
        | Some((n, r)) -> r.name + ";" + Ashes.Text.fromInt(n)
        | None -> "-"

let recursive said show xs acc =
    match xs with
        | [] -> acc
        | Ok(v) :: rest -> said(show)(rest)(acc + show(Some(v)))
        | Error(e) :: rest -> said(show)(rest)(acc + e)

let recursive last show xs acc =
    match xs with
        | [] -> acc
        | v :: rest ->
            Some((3, v))
            |> show
            |> last(show)(rest)

let recursive dotted show xs acc =
    match xs with
        | [] -> acc
        | v :: rest -> dotted(show)(rest)(acc + show(Some(v)) + ".")

let line n = said(ofList)([Ok([str(n), str(1), ""]), Ok([str(2), "l"])])("") + "|" + dotted(ofText)([str(n), str(2)])("") + last(ofRec)([Rec(name = str(n), jobs = []), Rec(name = "r", jobs = [str(n)])])("") + "|"

let recursive rounds (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        rounds(i - 1)(acc + Ashes.Text.length(line(i % 7)))

Ashes.IO.print(line(1) + " " + Ashes.Text.fromInt(rounds(1000)(0)))
