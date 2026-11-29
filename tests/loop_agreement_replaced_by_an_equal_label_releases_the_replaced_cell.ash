// expect: ulambda_4lambda_4p,ulambda_3lambda_3p,ulambda_2lambda_2p,ulambda_1lambda_1p,
// A present agreement replaced by a new Some cell built from an equal label: the replaced cell's
// own fields are released before the new cell may reuse it, and the last cell's at the exit.
type Definition =
    | MakeClosure(Int, Str)
    | Other(Int)
    | Nested(Definition)

type CaptureSite =
    | creator: List((Int, Definition))
    | sourceTemp: Int

type CaptureResolution =
    | CaptureKnown(Str)
    | CapturePending
    | CaptureUnknown

let recursive lookupAssociation key entries =
    match entries with
        | [] -> None
        | (k, v) :: tail ->
            if k == key
            then Some(v)
            else lookupAssociation(key)(tail)

let resolveLabel (definitions: List((Int, Definition))) (temp: Int) known =
    match lookupAssociation(temp)(definitions) with
        | Some(MakeClosure(_, label)) -> CaptureKnown(label)
        | Some(Other(_)) -> CapturePending
        | Some(Nested(_)) -> CapturePending
        | None -> CaptureUnknown

let recursive resolveGroup (sites: List(CaptureSite)) known (agreed: Maybe(Str)) (seen: List(Str)) (pending: Bool) =
    match sites with
        | [] ->
            if pending
            then CapturePending
            else
                match agreed with
                    | Some(label) ->
                        match seen with
                            | first :: _ -> CaptureKnown(first + label)
                            | [] -> CaptureKnown(label)
                    | None -> CapturePending
        | site :: tail ->
            match resolveLabel(site.creator)(site.sourceTemp)(known) with
                | CaptureUnknown -> CaptureUnknown
                | CapturePending -> resolveGroup(tail)(known)(agreed)(seen)(true)
                | CaptureKnown(label) ->
                    match agreed with
                        | None -> resolveGroup(tail)(known)(Some(label))(label :: seen)(pending)
                        | Some(previous) ->
                            if previous == label
                            then resolveGroup(tail)(known)(Some(label))(label :: seen)(pending)
                            else CaptureUnknown

let showGroup (result: CaptureResolution) =
    match result with
        | CaptureKnown(l) -> l
        | CapturePending -> "p"
        | CaptureUnknown -> "u"

let definitionsFor (n: Int) = [(1, MakeClosure(1)("lambda_" + Ashes.Text.fromInt(n % 10))), (2, Other(2)), (3, MakeClosure(3)("lambda_" + Ashes.Text.fromInt(n % 10))), (4, MakeClosure(4)("other" + Ashes.Text.fromInt(n)))]

let sitesFor (definitions: List((Int, Definition))) = [CaptureSite(creator = definitions, sourceTemp = 1), CaptureSite(creator = definitions, sourceTemp = 3), CaptureSite(creator = definitions, sourceTemp = 1), CaptureSite(creator = definitions, sourceTemp = 3)]

let probeWith (definitions: List((Int, Definition))) =
    showGroup(resolveGroup([CaptureSite(creator = definitions, sourceTemp = 3), CaptureSite(creator = definitions, sourceTemp = 4)])([])(None)([])(false)) + showGroup(resolveGroup(sitesFor(definitions))([])(None)([])(false)) + showGroup(resolveGroup([CaptureSite(creator = definitions, sourceTemp = 1), CaptureSite(creator = definitions, sourceTemp = 2)])([])(None)([])(false))

let recursive loop (n: Int) (acc: Str) =
    if n == 0
    then acc
    else
        loop(n - 1)(acc + probeWith(definitionsFor(n)) + ",")

""
|> loop(4)
|> Ashes.IO.print
