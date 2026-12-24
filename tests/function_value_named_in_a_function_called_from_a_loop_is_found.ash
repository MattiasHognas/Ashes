// expect: a,a;!aaaa aaa+aaa;a; 180
import Ashes.Text.trim
type Rec =
    | name: Str
    | jobs: List(Str)

let ofList found =
    match found with
        | Some(xs) -> Ashes.Text.join(",")(xs) + ";"
        | None -> "-"

let ofRec found =
    match found with
        | Some(r) -> r.name + Ashes.Text.join(".")(r.jobs)
        | None -> "-"

let recursive said show xs acc =
    match xs with
        | [] -> acc
        | Ok(v) :: rest -> said(show)(rest)(acc + show(Some(v)))
        | Error(e) :: rest -> said(show)(rest)(acc + e)

let recursive each change xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> each(change)(rest)(acc + change(x))

let lineOf n = said(ofList)([Ok([n, n]), Error("!")])("")

let recordOf n = said(ofRec)([Ok(Rec(name = n, jobs = [n]))])("")

let trimmedOf n = each(trim)([" " + n + " ", n])("")

let qualifiedOf n = each(Ashes.Text.trimEnd)([" " + n + " ", n])("")

let localOf n =
    (let joined xs = Ashes.Text.join("+")(xs)
    in each(joined)([[n, n], [n]])(""))

let calledAndHandedOn n = ofList(Some([n])) + said(ofList)([Ok([n])])("")

let all n = lineOf(n) + recordOf(n) + trimmedOf(n) + qualifiedOf(n) + localOf(n) + calledAndHandedOn(n)

let recursive rounds i total =
    if i <= 0
    then total
    else
        rounds(i - 1)(total + Ashes.Text.byteLength(lineOf("a")) + Ashes.Text.byteLength(recordOf("b")) + Ashes.Text.byteLength(trimmedOf("c")) + Ashes.Text.byteLength(qualifiedOf("d")) + Ashes.Text.byteLength(localOf("e")) + Ashes.Text.byteLength(calledAndHandedOn("f")))

Ashes.IO.print(all("a") + " " + Ashes.Text.fromInt(rounds(9)(0)))
