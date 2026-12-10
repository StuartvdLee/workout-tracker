const ISSUE_AUTHOR = 'StuartvdLee';
const CUSTOM_AGENT = 'spec-factory';

function isCopilot(assignee) {
  return ['copilot-swe-agent', 'copilot-swe-agent[bot]'].includes(assignee.login);
}

module.exports = async function dispatch({ github, context, core, token, model }) {
  const rawNumber = context.payload.issue?.number ?? context.payload.inputs?.issue_number;
  const issueNumber = Number(rawNumber);
  if (!/^[1-9]\d*$/.test(String(rawNumber)) || !Number.isSafeInteger(issueNumber)) {
    throw new Error('A positive, safe integer issue_number is required.');
  }

  const { data: issue } = await github.rest.issues.get({
    ...context.repo,
    issue_number: issueNumber
  });
  if (issue.pull_request || issue.user.login !== ISSUE_AUTHOR || issue.state !== 'open') {
    core.notice('Skipped: only open issues created by StuartvdLee are eligible.');
    return;
  }
  if (issue.assignees.some(isCopilot)) {
    core.notice('Skipped: Copilot is already assigned. Inspect the existing session before retrying.');
    return;
  }
  if (!token?.trim()) {
    throw new Error('Set the SPEC_FACTORY_TOKEN Actions secret to a user token; GITHUB_TOKEN cannot assign Copilot.');
  }
  if (!model?.trim() || model !== model.trim()) {
    throw new Error('Set SPEC_FACTORY_FUSION_STANDARD_MODEL to the verified Copilot Fusion Standard API model ID. No fallback is allowed.');
  }

  const { data: repository } = await github.rest.repos.get(context.repo);
  await github.rest.repos.getContent({
    ...context.repo,
    path: `.github/agents/${CUSTOM_AGENT}.agent.md`,
    ref: repository.default_branch
  });

  const { data: assignedIssue } = await github.request(
    'POST /repos/{owner}/{repo}/issues/{issue_number}/assignees',
    {
      ...context.repo,
      issue_number: issueNumber,
      assignees: ['copilot-swe-agent[bot]'],
      agent_assignment: {
        target_repo: `${context.repo.owner}/${context.repo.repo}`,
        base_branch: repository.default_branch,
        custom_agent: CUSTOM_AGENT,
        model,
        custom_instructions: [
          `Prepare reviewable Spec Kit artifacts for issue #${issueNumber} in this repository.`,
          'Use the issue title and body as the feature description and read relevant issue discussion.',
          'Follow .github/agents/spec-factory.agent.md through specify, plan, tasks, analyze, and severity remediation.',
          'Keep every stage in this assigned session with its configured model; do not delegate to agents with other models.',
          'Do not implement tasks, merge, or close the issue. Stop for StuartvdLee to inspect the artifacts.'
        ].join('\n')
      },
      headers: {
        accept: 'application/vnd.github+json',
        'X-GitHub-Api-Version': '2022-11-28'
      }
    }
  );
  if (!assignedIssue.assignees?.some(isCopilot)) {
    throw new Error('GitHub did not confirm the Copilot assignment. Inspect the issue and any session before retrying.');
  }
  core.notice(`Assigned issue #${issueNumber} to the artifact-only Spec Kit factory.`);
  await core.summary
    .addHeading('Spec Kit factory dispatched')
    .addRaw(`Issue #${issueNumber}; agent: ${CUSTOM_AGENT}. Copilot will create a separate branch and draft PR, then request review when the session finishes. Inspect the PR for READY or BLOCKED status; assignment alone is not artifact completion.`)
    .write();
};
